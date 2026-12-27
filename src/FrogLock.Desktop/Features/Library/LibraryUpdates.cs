using Avalonia.Threading;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryUpdates
{
    private readonly AppState _state;
    private readonly UpdateChecks _checks;
    private readonly InstallFromProvider _install;
    private readonly ApplyModUpdate _accept;
    private readonly ApplyChosen _apply;
    private readonly LibraryImages _images;
    private readonly Overlays _overlays;
    private readonly ILogger<LibraryUpdates> _logger;

    private readonly HashSet<Guid> _requested = [];

    private readonly HashSet<Guid> _done = [];

    private readonly Dictionary<Guid, UpdateStage> _waiting = [];

    private readonly Dictionary<Guid, OperationProgress> _progress = [];

    private readonly HashSet<Guid> _looked = [];

    private readonly HashSet<Guid> _unread = [];

    private bool _finishing;

    public LibraryUpdates(AppState state, UpdateChecks checks, InstallFromProvider install, ApplyModUpdate accept, ApplyChosen apply,
        LibraryImages images, Overlays overlays, ILogger<LibraryUpdates> logger, OperationQueue? queue = null)
    {
        _state = state;
        _checks = checks;
        _install = install;
        _accept = accept;
        _apply = apply;
        _images = images;
        _overlays = overlays;
        _logger = logger;
        if (queue is not null)
        {
            queue.ProgressChanged += (operation, progress) => Dispatcher.UIThread.Post(() =>
            {
                _progress[operation] = progress;
                Changed?.Invoke();
            });
        }
    }

    public event Action? Changed;

    public event Action? NotSaved;

    public bool IsBusy => _requested.Count > 0;

    public (int Done, int Total) Batch { get; private set; }

    public (UpdateStage Stage, double Fraction) StageOf(LibraryEntry entry, AppSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (entry.Release is not { } release)
        {
            return (UpdateStage.None, 0);
        }

        var mine = snapshot.Unfinished
            .Where(operation => snapshot.DownloadOf(operation) is { } job && job.Source.Item == release.Item && job.Source.OfferHash != release.OfferHash)
            .ToList();
        if (mine.Count > 0)
        {
            if (mine.FirstOrDefault(operation => operation.State == OperationState.Running) is not { } running)
            {
                return (UpdateStage.Queued, 0);
            }

            return _progress.GetValueOrDefault(running.Id) switch
            {
                { Phase: OperationPhase.Downloading, Total: > 0 } progress => (UpdateStage.Downloading, Math.Clamp((double)progress.Completed / progress.Total, 0, 1)),
                { Phase: OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving } => (UpdateStage.Checking, 1),
                _ => (UpdateStage.Downloading, 0),
            };
        }

        var available = entry.Staged is not null || _checks.For(entry.Id) is { IsAvailable: true };
        if (_waiting.TryGetValue(entry.Id, out var waiting) && available)
        {
            return (waiting, 0);
        }

        if (_requested.Contains(entry.Id) && entry.Staged is not null)
        {
            return (UpdateStage.Checking, 1);
        }

        return available ? (UpdateStage.Available, 0)
            : _done.Contains(entry.Id) ? (UpdateStage.Done, 0)
            : (UpdateStage.None, 0);
    }

    public Task UpdateAsync(Guid entryId) => UpdateAsync([entryId]);

    public async Task UpdateAsync(IReadOnlyList<Guid> entryIds)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        if (!IsBusy)
        {
            Batch = (0, 0);
        }

        Batch = (Batch.Done, Batch.Total + entryIds.Count);
        foreach (var entryId in entryIds)
        {
            _waiting.Remove(entryId);
            _done.Remove(entryId);
            _requested.Add(entryId);
        }

        Changed?.Invoke();
        foreach (var entryId in entryIds)
        {
            await StartAsync(entryId);
        }

        _state.Refresh();
        await FinishAsync();
    }

    public void Forget()
    {
        _requested.Clear();
        Batch = (0, 0);
        Changed?.Invoke();
    }

    public void OpenReview(Guid entryId) => _overlays.Open(new UpdateReviewRoute(entryId));

    public void ForgetDone()
    {
        _done.Clear();
        _looked.ExceptWith(_unread);
        _unread.Clear();
    }

    public async Task FinishAsync()
    {
        if (_finishing || _requested.Count == 0)
        {
            return;
        }

        _finishing = true;
        try
        {
            var snapshot = _state.Snapshot;
            foreach (var entryId in _requested.ToList())
            {
                if (snapshot.Entries.FirstOrDefault(entry => entry.Id == entryId) is not { Release: { } release } entry)
                {
                    Finished(entryId);
                    continue;
                }

                if (snapshot.Unfinished.Any(operation => snapshot.DownloadOf(operation)?.Source.Item == release.Item))
                {
                    continue;
                }

                if (entry.Staged is null)
                {
                    Finished(entryId);
                    continue;
                }

                await UseAsync(entry);
            }
        }
        finally
        {
            _finishing = false;
            Changed?.Invoke();
        }
    }

    public async Task LookForChangesAsync(IReadOnlyList<LibraryEntry> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var pending = entries.Where(entry => entry.Release is not null && _looked.Add(entry.Id) && _checks.For(entry.Id) is null && entry.Staged is null).ToList();
        var left = pending.Select(entry => entry.Id).ToHashSet();
        var changed = new List<LibraryEntry>();
        var unknown = new List<LibraryEntry>();
        try
        {
            await EachAsync(pending, async entry =>
            {
                var known = await _images.KnownPublicationAsync(entry.Release, cancellationToken);
                (known is null ? unknown : HasChanged(entry, known) ? changed : null)?.Add(entry);
            });
            left = [.. changed.Concat(unknown).Select(entry => entry.Id)];
            await EachAsync(changed, async entry =>
            {
                await _checks.CheckAsync(entry.Id, cancellationToken);
                left.Remove(entry.Id);
            });
            await EachAsync(unknown, async entry =>
            {
                var read = await _images.PublicationAsync(entry.Release, cancellationToken);
                if (read is null)
                {
                    _unread.Add(entry.Id);
                }
                else if (HasChanged(entry, read))
                {
                    await _checks.CheckAsync(entry.Id, cancellationToken);
                }

                left.Remove(entry.Id);
            });
        }
        catch (OperationCanceledException)
        {
            _looked.ExceptWith(left);
        }
    }

    private static bool HasChanged(LibraryEntry entry, LibraryPublication publication) => publication.Item.Updated > entry.Release!.InstalledAt;

    private static async Task EachAsync(IEnumerable<LibraryEntry> entries, Func<LibraryEntry, Task> look)
    {
        foreach (var entry in entries)
        {
            try
            {
                await look(entry);
            }
#pragma warning disable CA1031
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
            }
        }
    }

    public async Task<int> CheckAllAsync(IReadOnlyList<LibraryEntry> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var found = entries.Count(entry => entry.Staged is not null);
        foreach (var entry in entries.Where(entry => entry.Release is not null && entry.Staged is null))
        {
            try
            {
                if (await _checks.CheckAsync(entry.Id, cancellationToken) is { IsAvailable: true })
                {
                    found++;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
#pragma warning disable CA1031
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        Changed?.Invoke();
        return found;
    }

    internal static IReadOnlyList<DownloadableFile>? FilesFor(InstalledRelease installed, ModRelease current)
    {
        var kept = current.Files.Where(file => installed.Files.Any(known => known.Id == file.Id)).ToList();
        if (kept.Count == installed.Files.Count && kept.Count > 0)
        {
            return kept;
        }

        return current.Files is [var only] && installed.Files.Count == 1 ? [only] : null;
    }

    private async Task StartAsync(Guid entryId)
    {
        if (_state.Snapshot.Entries.FirstOrDefault(entry => entry.Id == entryId) is not { Release: { } installed } entry)
        {
            Finished(entryId);
            return;
        }

        if (entry.Staged is not null)
        {
            return;
        }

        try
        {
            var offer = _checks.For(entryId) is { IsAvailable: true } known ? known : await _checks.CheckAsync(entryId, CancellationToken.None);
            if (offer is not { IsAvailable: true, Current: { } current })
            {
                Finished(entryId);
                return;
            }

            if (FilesFor(installed, current) is not { } files)
            {
                Wait(entryId, UpdateStage.NeedsChoice);
                return;
            }

            await _install.ExecuteAsync(current, entry.Name, files, CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            Wait(entryId, UpdateStage.NeedsChoice);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Refuse(entryId, exception);
        }
    }

    private async Task UseAsync(LibraryEntry entry)
    {
        try
        {
            await _accept.ExecuteAsync(entry.Id, null, CancellationToken.None);
        }
        catch (UpdateChoiceRequiredException)
        {
            Wait(entry.Id, UpdateStage.NeedsChoice);
            return;
        }
        catch (FailureException failure) when (failure.Failure.Code == FailureCode.UpdateNeedsApproval)
        {
            Wait(entry.Id, UpdateStage.NeedsReview);
            return;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            Wait(entry.Id, UpdateStage.NeedsChoice);
            return;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Refuse(entry.Id, exception);
            return;
        }

        if (_checks.For(entry.Id) is { } offer)
        {
            _checks.Record(offer with { State = UpdateState.UpToDate });
        }

        _done.Add(entry.Id);
        Finished(entry.Id);
        _state.Refresh();
        try
        {
            await _apply.RequestAsync(automatic: true);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotAppliedLog(_logger, exception);
        }
    }

    private void Refuse(Guid entryId, Exception exception)
    {
        NotSavedLog(_logger, exception);
        Finished(entryId);
        NotSaved?.Invoke();
    }

    private void Wait(Guid entryId, UpdateStage stage)
    {
        _waiting[entryId] = stage;
        Finished(entryId);
    }

    private void Finished(Guid entryId)
    {
        if (_requested.Remove(entryId))
        {
            Batch = (Batch.Done + 1, Batch.Total);
        }

        if (_requested.Count == 0)
        {
            Batch = (0, 0);
        }

        Changed?.Invoke();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo guardar la actualización de un mod")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "La actualización quedó guardada, pero no se pudo pedir que se aplique")]
    private static partial void NotAppliedLog(ILogger logger, Exception exception);
}
