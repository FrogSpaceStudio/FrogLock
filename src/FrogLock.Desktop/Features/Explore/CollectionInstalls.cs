using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public enum CollectionHold
{
    NeedsChoice,

    NothingToInstall,

    Failed,
}

public sealed class CollectionInstalls(StartCollectionProfile start, GetModDetail detail, InstallFromProvider install, ILibraryStore library,
    IProfileStore profiles, IDownloadStore downloads, IOperationLog log, IWriteBatch writes, EditDraft edit, ApplyChosen apply, AppState state)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ProviderItemId, Dictionary<ProviderItemId, CollectionHold>> _holds = [];
    private readonly HashSet<ProviderItemId> _running = [];

    public event Action? Changed;

    public bool IsStarting(ProviderItemId collection)
    {
        lock (_gate)
        {
            return _running.Contains(collection);
        }
    }

    public IReadOnlyDictionary<ProviderItemId, CollectionHold> HoldsOf(ProviderItemId collection)
    {
        lock (_gate)
        {
            return _holds.TryGetValue(collection, out var holds) ? new Dictionary<ProviderItemId, CollectionHold>(holds) : [];
        }
    }

    public async Task<string?> ExecuteAsync(CatalogItem collection, IReadOnlyList<CatalogItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(items);
        lock (_gate)
        {
            if (items.Count == 0 || !_running.Add(collection.Id))
            {
                return null;
            }

            _holds.Remove(collection.Id);
        }

        try
        {
            var profile = await start.ExecuteAsync(collection.Id, collection.Name, [.. items.Select(item => item.Id)], cancellationToken);
            state.Refresh();
            foreach (var item in items)
            {
                await StartAsync(collection.Id, profile.Id, item, cancellationToken);
                Changed?.Invoke();
            }

            return null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return FailureTexts.Of(exception);
        }
        finally
        {
            lock (_gate)
            {
                _running.Remove(collection.Id);
            }

            Changed?.Invoke();
            state.Refresh();
            await SettleAsync(null);
        }
    }

    public async Task<bool> ArrivedAsync(LibraryEntry entry, bool approved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Release?.Item is not { } item || profiles.Awaiting(item) is not { Count: > 0 } waiting)
        {
            return false;
        }

        foreach (var profile in waiting)
        {
            if (approved)
            {
                await ActivateAsync(entry.Id, profile, cancellationToken).ConfigureAwait(false);
            }

            await writes.ExecuteAsync(batch => profiles.StopAwaiting(batch, profile, item), cancellationToken).ConfigureAwait(false);
        }

        if (profiles.Current() is { } chosen && waiting.Contains(chosen.Id))
        {
            await SettleAsync(item).ConfigureAwait(false);
        }

        return true;
    }

    public async Task SettleAsync(ProviderItemId? finished)
    {
        if (profiles.Current() is not { } chosen)
        {
            return;
        }

        List<ProviderItemId> running;
        lock (_gate)
        {
            running = [.. _running];
        }

        if (running.Any(collection => profiles.OfCollection(collection)?.Id == chosen.Id))
        {
            return;
        }

        var moving = profiles.AwaitedBy(chosen.Id).Any(item => item != finished && IsMoving(item));
        if (!moving)
        {
            await apply.RequestAsync().ConfigureAwait(false);
        }
    }

    public async Task FailedAsync(ProviderItemId item)
    {
        if (profiles.Current() is { } chosen && profiles.Awaiting(item).Contains(chosen.Id))
        {
            await SettleAsync(item).ConfigureAwait(false);
        }
    }

    public bool IsMoving(ProviderItemId item)
    {
        var jobs = downloads.ForItem(item).Select(job => job.Input).ToHashSet(StringComparer.Ordinal);
        return jobs.Count > 0 && log.Unfinished().Any(operation => operation.Kind == OperationKind.Download && jobs.Contains(operation.Input));
    }

    private async Task StartAsync(ProviderItemId collection, Guid profile, CatalogItem item, CancellationToken cancellationToken)
    {
        if (library.FindInstalled(item.Id) is { } present)
        {
            await ActivateAsync(present.Id, profile, cancellationToken);
            await writes.ExecuteAsync(batch => profiles.StopAwaiting(batch, profile, item.Id), cancellationToken);
            return;
        }

        try
        {
            var shown = await detail.ExecuteAsync(item.Id, cancellationToken);
            var files = shown.Profile.Release.Files.Where(file => !file.IsRar).ToList();
            switch (files.Count)
            {
                case 0:
                    Hold(collection, item.Id, CollectionHold.NothingToInstall);
                    await writes.ExecuteAsync(batch => profiles.StopAwaiting(batch, profile, item.Id), cancellationToken);
                    break;
                case 1:
                    await install.ExecuteAsync(shown.Profile.Release, shown.Profile.Item.Name, files, cancellationToken);
                    break;
                default:
                    Hold(collection, item.Id, CollectionHold.NeedsChoice);
                    break;
            }
        }
        catch (Exception exception) when (exception is CatalogUnavailableException or InvalidOperationException)
        {
            Hold(collection, item.Id, CollectionHold.Failed);
        }
    }

    private void Hold(ProviderItemId collection, ProviderItemId item, CollectionHold hold)
    {
        lock (_gate)
        {
            if (!_holds.TryGetValue(collection, out var holds))
            {
                _holds[collection] = holds = [];
            }

            holds[item] = hold;
        }
    }

    private async Task ActivateAsync(Guid entryId, Guid profile, CancellationToken cancellationToken)
    {
        try
        {
            await edit.ExecuteAsync(new ActivateEntry(entryId), profile, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
        }
    }
}
