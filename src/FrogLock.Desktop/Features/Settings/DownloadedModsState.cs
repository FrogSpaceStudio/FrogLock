using System.Collections.Concurrent;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Installations;
using FrogLock.Core.Library;
using FrogLock.Core.Migration;
using FrogLock.Core.Operations;
using FrogLock.Core.Store;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class DownloadedModsState : ObservableObject
{
    private readonly ListOwnMods _own;
    private readonly ListOtherMods _others;
    private readonly RemoveEntry _remove;
    private readonly IBlobStore _blobs;
    private readonly OperationQueue _queue;
    private readonly IOperationLog _log;
    private readonly InstallationState _installations;
    private readonly ProbeGameState _probe;
    private readonly ApplyWaiting _apply;
    private readonly ILogger<DownloadedModsState> _logger;

    private readonly ConcurrentDictionary<Guid, RemovedOriginals> _recycled = new();
    private readonly ConcurrentDictionary<Guid, FreedSpace> _freed = new();

    private Unwanted? _unwanted;

    private bool _removing;
    private bool _freeing;

    private bool _again;

    public DownloadedModsState(ListOwnMods own, ListOtherMods others, RemoveEntry remove, IBlobStore blobs, OperationQueue queue, IOperationLog log,
        InstallationState installations, ProbeGameState probe, ApplyWaiting apply, ILogger<DownloadedModsState> logger)
    {
        _own = own;
        _others = others;
        _remove = remove;
        _blobs = blobs;
        _queue = queue;
        _log = log;
        _installations = installations;
        _probe = probe;
        _apply = apply;
        _logger = logger;
        queue.Changed += operation =>
        {
            if (MovesOwnMods(operation) && IsOver(operation))
            {
                Dispatcher.UIThread.Post(() => _ = FreeAsync());
            }
        };
        installations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstallationState.Capabilities) && Removal is { IsRunning: true })
            {
                _ = FreeAsync();
            }
        };
    }

    [ObservableProperty]
    public partial ModRemoval? Removal { get; private set; }

    public OwnMods Own() => _own.Execute(InGame() ?? new Dictionary<Sha256, long>());

    public (OwnMods Own, long Bytes) Measure()
    {
        var own = Own();
        if (_installations is not { Selected.Installation.Root: { } root, Ports: { } ports })
        {
            return (own, own.Bytes);
        }

        try
        {
            return (own, own.Bytes + _others.Measure(root, ports.Tree.Observe(_installations.ReadBuild()).GameInfo));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            NotLookedLog(_logger, exception);
            return (own, own.Bytes);
        }
    }

    public async Task<DownloadedMods> LookAsync(CancellationToken cancellationToken)
    {
        var own = await Task.Run(Own, cancellationToken);
        if (_installations is not { Selected: { Installation.Root: { } root } selected, Ports: { } ports })
        {
            return new DownloadedMods(own, null, OthersUnseen.NoInstallation);
        }

        try
        {
            return new DownloadedMods(own, await Task.Run(() =>
                _others.ExecuteAsync(root, ports.Tree.Observe(_installations.ReadBuild()).GameInfo, cancellationToken), cancellationToken)) { Installation = selected.Id.ToString() };
        }
        catch (IsolationUnavailableException)
        {
            return new DownloadedMods(own, null, OthersUnseen.NoIsolation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            NotLookedLog(_logger, exception);
            return new DownloadedMods(own, null, OthersUnseen.NotReadable);
        }
    }

    public OthersBlock Blocked() => _installations.Capabilities switch
    {
        { Apply.IsAvailable: true, Game: GameRunState.Closed } => OthersBlock.None,
        { Apply.IsAvailable: true } or { Apply.Reason: CapabilityReason.GameRunning or CapabilityReason.SteamUpdating } => OthersBlock.GameNotClosed,
        _ => OthersBlock.NotAllowed,
    };

    public async Task RemoveAsync(ModsToRemove what)
    {
        ArgumentNullException.ThrowIfNull(what);
        if (Removal is { IsRunning: true } || what is { Count: 0, Leftovers: false })
        {
            return;
        }

        Removal = new ModRemoval(what);
        _removing = true;
        try
        {
            if (what.Others.Count > 0)
            {
                await RecycleAsync(what);
            }

            if (Removal is not { Stopped: true } && (what.Own.Count > 0 || what.Leftovers))
            {
                await RemoveOwnAsync(what);
            }
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Fail(Failure.Of(exception));
        }
        finally
        {
            _removing = false;
        }

        if (_unwanted is null)
        {
            Show(removal => removal with { IsRunning = false });
        }
        else
        {
            await FreeAsync();
        }
    }

    public void Forget()
    {
        if (Removal is { IsRunning: false })
        {
            Removal = null;
        }
    }

    public async Task RecycleAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (_installations is not { Selected: { } selected, Ports: { } ports } || selected.Id.ToString() != operation.InstallationId)
        {
            throw new FailureException(new Failure(FailureCode.OriginalsNotRemoved));
        }

        await ports.RecycleOtherMods.ExecuteAsync(ShownFiles.Parse(operation.Input), _installations.EvaluateNow().Apply,
            _probe.Execute(selected.Installation) == GameRunState.Closed, progress, soFar => _recycled[operation.Id] = soFar, cancellationToken).ConfigureAwait(false);
    }

    public async Task FreeAsync(Operation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        _freed[operation.Id] = await _blobs.FreeAsync(SpaceToFree.Parse(operation.Input).Artifacts, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecycleAsync(ModsToRemove what)
    {
        var mods = what.Others;
        if (_installations.InstallationId is not { } installation || installation != what.Installation)
        {
            Fail(new Failure(FailureCode.OriginalsNotRemoved));
            return;
        }

        var ends = mods.Select((_, index) => mods.Take(index + 1).Sum(mod => mod.Files.Count)).ToList();
        var input = new ShownFiles([.. mods.SelectMany(mod => mod.Files).Select(file => file.AsShown())]).ToInput();
        var operation = await RunAsync(OperationKind.RecycleMods, installation, input,
            step => Show(removal => removal with { Done = ends.Count(end => end <= step.Completed) }));
        if (_recycled.TryRemove(operation.Id, out var outcome))
        {
            var kept = outcome.Kept.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var removed = mods.Zip(ends).Count(mod => mod.Second <= outcome.Looked && !mod.First.Files.Any(file => kept.Contains(file.Path)));
            Show(removal => removal with { Removed = removal.Removed + removed, RecycledBytes = outcome.Bytes, KeptFiles = outcome.Kept.Count });
        }

        if (operation.State == OperationState.Cancelled)
        {
            Show(removal => removal with { Stopped = true });
            return;
        }

        if (operation.State != OperationState.Succeeded)
        {
            Fail(operation.Failure ?? new Failure(FailureCode.OriginalsNotRemoved));
        }

        Show(removal => removal with { Done = mods.Count });
    }

    private async Task RemoveOwnAsync(ModsToRemove what)
    {
        var artifacts = new HashSet<Sha256>();
        foreach (var mod in what.Own)
        {
            try
            {
                await Task.Run(() => _remove.ExecuteAsync(mod.Entry.Id, CancellationToken.None));
                artifacts.UnionWith(mod.Entry.Artifacts);
                Show(removal => removal with { Removed = removal.Removed + 1 });
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Fail(Failure.Of(exception));
            }

            Show(removal => removal with { Done = removal.Done + 1 });
        }

        if (what.Leftovers)
        {
            artifacts.UnionWith(await Task.Run(Ownerless));
        }

        if (_unwanted is { } waiting)
        {
            artifacts.UnionWith(waiting.Artifacts);
        }

        var unwanted = new Unwanted(artifacts, 0, _installations.InstallationId);
        var inGame = await Task.Run(() => Left(unwanted).InGame);
        _unwanted = artifacts.Count > 0 ? unwanted with { InGame = inGame } : null;
        await _apply.ExecuteAsync();
    }

    private async Task FreeAsync()
    {
        if (_unwanted is null || _removing)
        {
            return;
        }

        if (_freeing)
        {
            _again = true;
            return;
        }

        _freeing = true;
        try
        {
            do
            {
                _again = false;
            }
            while (await FreeOnceAsync() && _again && _unwanted is not null);

            if (_unwanted is null && !_removing)
            {
                Show(removal => removal with { IsRunning = false });
            }
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Fail(Failure.Of(exception));
            Show(removal => removal with { IsRunning = false });
        }
        finally
        {
            _freeing = false;
        }
    }

    private async Task<bool> FreeOnceAsync()
    {
        var (unwanted, what) = (_unwanted!, Removal?.What);
        var (isChanging, isClosed) = await Task.Run(() => (_log.Unfinished().Any(MovesOwnMods),
            _installations.Selected is not { } selected || _probe.Execute(selected.Installation) == GameRunState.Closed));
        if (isChanging)
        {
            if (!isClosed)
            {
                var pending = await Task.Run(() => Left(unwanted));
                ShowIn(what, removal => removal with { IsRunning = false, WaitingBytes = pending.Stored + pending.InGame });
            }

            return _again;
        }

        var operation = await RunAsync(OperationKind.FreeSpace, null, new SpaceToFree([.. unwanted.Artifacts]).ToInput(), null);
        _freed.TryRemove(operation.Id, out var freed);
        Unwanted current;
        (IReadOnlySet<Sha256> Artifacts, long Stored, long InGame) left;
        do
        {
            current = _unwanted!;
            left = await Task.Run(() => Left(current));
        }
        while (!ReferenceEquals(_unwanted, current));

        _unwanted = left.Artifacts.Count > 0 ? current with { Artifacts = left.Artifacts, InGame = left.InGame } : null;
        ShowIn(what, removal => removal with
        {
            IsRunning = false,
            FreedBytes = removal.FreedBytes + (freed?.Bytes ?? 0) + Math.Max(0, unwanted.InGame - left.InGame),
            WaitingBytes = left.Stored + left.InGame,
            Failure = removal.Failure ?? operation.Failure,
        });
        return true;
    }

    private (IReadOnlySet<Sha256> Artifacts, long Stored, long InGame) Left(Unwanted unwanted)
    {
        var stored = _blobs.Sizes();
        var published = _installations.InstallationId == unwanted.Installation ? InGame() : null;
        var wanted = Wanted();
        var used = HeldBy(HolderKind.Installation).Concat(HeldBy(HolderKind.Operation)).ToHashSet();
        var left = unwanted.Artifacts.Where(artifact => !wanted.Contains(artifact)
            && (published is null || stored.ContainsKey(artifact) || published.ContainsKey(artifact))).ToHashSet();
        return (left, left.Where(used.Contains).Sum(artifact => stored.GetValueOrDefault(artifact)),
            published is null ? unwanted.InGame : left.Sum(artifact => published.GetValueOrDefault(artifact)));
    }

    private HashSet<Sha256> Ownerless()
    {
        var there = _blobs.Sizes().Keys.Concat(InGame()?.Keys ?? []).ToHashSet();
        there.ExceptWith(Wanted());
        return there;
    }

    private HashSet<Sha256> Wanted() => [.. HeldBy(HolderKind.LibraryEntry), .. HeldBy(HolderKind.DownloadJob)];

    private IEnumerable<Sha256> HeldBy(HolderKind kind) => _blobs.ReferencesHeldBy(kind).Select(reference => reference.Artifact);

    private IReadOnlyDictionary<Sha256, long>? InGame()
    {
        try
        {
            return _installations.Ports?.Tree.ReadManifest()?.BytesByArtifact() ?? new Dictionary<Sha256, long>();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            NotLookedLog(_logger, exception);
            return null;
        }
    }

    private async Task<Operation> RunAsync(OperationKind kind, string? installation, string input, Action<OperationProgress>? show)
    {
        var over = new TaskCompletionSource<Operation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new ConcurrentDictionary<Guid, Operation>();
        Guid? mine = null;
        void OnChanged(Operation operation)
        {
            if (operation.Kind == kind && IsOver(operation))
            {
                finished[operation.Id] = operation;
                Dispatcher.UIThread.Post(Check);
            }
        }

        void Check()
        {
            if (mine is { } id && finished.TryGetValue(id, out var operation))
            {
                over.TrySetResult(operation);
            }
        }

        void OnProgress(Guid operation, OperationProgress progress) => Dispatcher.UIThread.Post(() =>
        {
            if (operation == mine)
            {
                show?.Invoke(progress);
            }
        });

        _queue.Changed += OnChanged;
        _queue.ProgressChanged += OnProgress;
        try
        {
            mine = (await _queue.EnqueueAsync(kind, installation, input, CancellationToken.None)).Id;
            Check();
            return await over.Task;
        }
        finally
        {
            _queue.Changed -= OnChanged;
            _queue.ProgressChanged -= OnProgress;
        }
    }

    private void Fail(Failure failure) => Show(removal => removal with { Failure = removal.Failure ?? failure });

    private void Show(Func<ModRemoval, ModRemoval> change)
    {
        if (Removal is { } removal)
        {
            Removal = change(removal);
        }
    }

    private void ShowIn(ModsToRemove? what, Func<ModRemoval, ModRemoval> change)
    {
        if (Removal is { } removal && ReferenceEquals(removal.What, what))
        {
            Show(change);
        }
    }

    private static bool MovesOwnMods(Operation operation) =>
        AppSnapshot.ChangesMods(operation) && operation.Kind != OperationKind.RecycleMods && operation.Kind != OperationKind.RemoveOriginals;

    private static bool IsOver(Operation operation) =>
        operation.State is OperationState.Succeeded or OperationState.Failed or OperationState.Cancelled;

    private sealed record Unwanted(IReadOnlySet<Sha256> Artifacts, long InGame, string? Installation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo mirar qué mods hay en el juego")]
    private static partial void NotLookedLog(ILogger logger, Exception exception);
}
