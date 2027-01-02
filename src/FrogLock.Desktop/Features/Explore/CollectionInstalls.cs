using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed record CollectionBatch(CatalogItem Collection, IReadOnlyList<CatalogItem> Items)
{
    public IReadOnlyList<ProviderItemId> WithVersions { get; init; } = [];
}

public enum CollectionHold
{
    NothingToInstall,

    Failed,
}

public sealed class CollectionInstalls(StartCollectionProfile start, ICatalogProvider catalog, InstallFromProvider install, ILibraryStore library,
    IProfileStore profiles, IDownloadStore downloads, IOperationLog log, IWriteBatch writes, EditDraft edit, ApplyChosen apply, AppState state,
    LibraryImages images, ReadLoadRanks ranks, TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ProviderItemId, Dictionary<ProviderItemId, CollectionHold>> _holds = [];
    private readonly HashSet<ProviderItemId> _running = [];
    private readonly List<CollectionBatch> _batches = [];

    public IReadOnlyList<CollectionBatch> Batches
    {
        get
        {
            lock (_gate)
            {
                return [.. _batches];
            }
        }
    }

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

    public async Task<CollectionPlan> PlanAsync(IReadOnlyList<CatalogItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var held = await Task.Run(() => items.Where(item => library.FindInstalled(item.Id) is not null).Select(item => item.Id).ToHashSet(), cancellationToken);
        var releases = new Dictionary<ProviderItemId, ModRelease>();
        foreach (var section in items.Where(item => !held.Contains(item.Id)).GroupBy(item => item.Id.Section))
        {
            var read = await catalog.GetReleasesAsync(section.Key, [.. section.Select(item => item.Id.Id)], cancellationToken);
            foreach (var release in read.Values)
            {
                releases[release.Item] = release;
            }
        }

        return CollectionPlan.Of(items, releases, held.Contains, time.GetUtcNow());
    }

    public async Task<string?> ExecuteAsync(CatalogItem collection, CollectionPlan plan, IReadOnlyDictionary<ProviderItemId, DownloadableFile> chosen,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(chosen);
        var wanted = plan.Wanted.ToList();
        lock (_gate)
        {
            if (!_running.Add(collection.Id))
            {
                return null;
            }

            _holds.Remove(collection.Id);
            foreach (var mod in plan.Mods)
            {
                if (mod.State is CollectionModState.NothingToOpen or CollectionModState.Unreadable)
                {
                    Hold(collection.Id, mod.Item.Id, mod.State == CollectionModState.NothingToOpen ? CollectionHold.NothingToInstall : CollectionHold.Failed);
                }
            }
        }

        try
        {
            if (wanted.Count == 0)
            {
                return null;
            }

            List<ProviderItemId> items = [.. wanted.Select(mod => mod.Item.Id)];
            var profile = (IsSetAside(collection.Id) ? await AwaitAsync(collection.Id, items, cancellationToken) : null)
                ?? await start.ExecuteAsync(collection.Id, collection.Name, items, cancellationToken);
            lock (_gate)
            {
                _batches.RemoveAll(batch => batch.Collection.Id == collection.Id);
                _batches.Add(new CollectionBatch(collection, [.. wanted.Select(mod => mod.Item)])
                {
                    WithVersions = [.. wanted.Where(mod => mod.Options.Count > 1).Select(mod => mod.Item.Id)],
                });
            }

            state.Refresh();
            images.Listed(collection.Id, [.. wanted.Select(mod => mod.Item)]);
            var read = await ranks.ExecuteAsync(cancellationToken);
            foreach (var mod in wanted)
            {
                await StartAsync(collection.Id, profile.Id, mod, read, chosen.GetValueOrDefault(mod.Item.Id), cancellationToken);
            }

            Changed?.Invoke();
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
            if (!IsSetAside(collection.Id))
            {
                await SettleAsync(null);
            }
        }
    }

    private bool IsSetAside(ProviderItemId collection) => profiles.OfCollection(collection) is { } own && profiles.Current()?.Id != own.Id;

    private Task<Profile?> AwaitAsync(ProviderItemId collection, IReadOnlyList<ProviderItemId> items, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            var own = profiles.OfCollection(batch, collection);
            if (own is not null)
            {
                profiles.Await(batch, own.Id, items);
            }

            return own;
        }, cancellationToken);

    public async Task<string?> AddAsync(CatalogItem collection, CatalogItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(item);
        var reason = await AddOneAsync(collection, item);
        Changed?.Invoke();
        state.Refresh();
        await state.Refreshing;
        return cancellationToken.IsCancellationRequested ? null : reason;
    }

    private async Task<string?> AddOneAsync(CatalogItem collection, CatalogItem item)
    {
        if (profiles.OfCollection(collection.Id) is null)
        {
            return FailureTexts.Of(WithoutProfile(collection.Id));
        }

        lock (_gate)
        {
            _holds.GetValueOrDefault(collection.Id)?.Remove(item.Id);
        }

        try
        {
            var mod = (await PlanAsync([item], CancellationToken.None)).Mods[0];
            if (mod.State is CollectionModState.NothingToOpen or CollectionModState.Unreadable)
            {
                var isEmpty = mod.State == CollectionModState.NothingToOpen;
                Hold(collection.Id, item.Id, isEmpty ? CollectionHold.NothingToInstall : CollectionHold.Failed);
                return isEmpty ? Strings.Explore_StateUnavailable : Strings.Catalog_InvalidResponse;
            }

            var profile = await AwaitAsync(collection.Id, [item.Id], CancellationToken.None) ?? throw WithoutProfile(collection.Id);
            Join(collection, mod);
            var reason = await StartAsync(collection.Id, profile.Id, mod, await ranks.ExecuteAsync(CancellationToken.None), chosen: null, CancellationToken.None);
            if (reason is null && profiles.Current()?.Id == profile.Id)
            {
                await SettleAsync(null);
            }

            return reason;
        }
        catch (CatalogUnavailableException exception)
        {
            Hold(collection.Id, item.Id, CollectionHold.Failed);
            return FailureTexts.Of(exception);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return FailureTexts.Of(exception);
        }

        static InvalidOperationException WithoutProfile(ProviderItemId collection) => new(collection.ToString());
    }

    private void Join(CatalogItem collection, CollectionMod mod)
    {
        lock (_gate)
        {
            var at = _batches.FindIndex(batch => batch.Collection.Id == collection.Id);
            var known = at < 0 ? new CollectionBatch(collection, []) : _batches[at];
            var joined = known with
            {
                Items = [.. known.Items.Where(item => item.Id != mod.Item.Id), mod.Item],
                WithVersions = [.. known.WithVersions.Where(item => item != mod.Item.Id), .. mod.Options.Count > 1 ? [mod.Item.Id] : Array.Empty<ProviderItemId>()],
            };
            if (at < 0)
            {
                _batches.Add(joined);
            }
            else
            {
                _batches[at] = joined;
            }
        }
    }

    public async Task<bool> ArrivedAsync(LibraryEntry entry, bool approved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Release?.Item is not { } item || profiles.Awaiting(item) is not { Count: > 0 } waiting)
        {
            return false;
        }

        if (approved)
        {
            await images.LearnAsync(entry.Release, cancellationToken).ConfigureAwait(false);
        }

        var order = approved ? (await ranks.ExecuteAsync(CancellationToken.None).ConfigureAwait(false)).Activate(entry.Id) : null;
        foreach (var profile in waiting)
        {
            if (order is not null)
            {
                await ActivateAsync(order, profile, CancellationToken.None).ConfigureAwait(false);
            }

            await writes.ExecuteAsync(batch => profiles.StopAwaiting(batch, profile, item), CancellationToken.None).ConfigureAwait(false);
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

        var onTheirWay = OnTheirWay();
        if (!profiles.AwaitedBy(chosen.Id).Any(item => item != finished && onTheirWay.Contains(item)))
        {
            await apply.RequestAsync(automatic: true).ConfigureAwait(false);
        }
    }

    public async Task FailedAsync(ProviderItemId item)
    {
        if (profiles.Current() is { } chosen && profiles.Awaiting(item).Contains(chosen.Id))
        {
            await SettleAsync(item).ConfigureAwait(false);
        }
    }

    public IReadOnlySet<ProviderItemId> OnTheirWay()
    {
        var inputs = log.Unfinished().Where(operation => operation.Kind == OperationKind.Download).Select(operation => operation.Input).ToList();
        if (inputs.Count == 0)
        {
            return new HashSet<ProviderItemId>();
        }

        var active = downloads.Active().ToDictionary(job => job.Input, job => job.Source.Item, StringComparer.Ordinal);
        return inputs.Select(input => active.GetValueOrDefault(input) ?? downloads.Find(DownloadJob.ParseInput(input))?.Source.Item)
            .OfType<ProviderItemId>().ToHashSet();
    }

    private async Task<string?> StartAsync(ProviderItemId collection, Guid profile, CollectionMod mod, LoadRanks read, DownloadableFile? chosen, CancellationToken cancellationToken)
    {
        var item = mod.Item;
        if (library.FindInstalled(item.Id) is { } present)
        {
            await ActivateAsync(read.Activate(present.Id), profile, cancellationToken);
            await writes.ExecuteAsync(batch => profiles.StopAwaiting(batch, profile, item.Id), cancellationToken);
            return null;
        }

        var picked = chosen is null || !mod.Options.Contains(chosen) || chosen == mod.Recommended;
        var file = picked ? mod.Recommended : chosen;
        if (mod.Release is not { } release || file is null)
        {
            Hold(collection, item.Id, CollectionHold.Failed);
            return Strings.Catalog_InvalidResponse;
        }

        try
        {
            await install.ExecuteAsync(release, item.Name, [file], cancellationToken, picked);
            return null;
        }
        catch (InvalidOperationException exception)
        {
            Hold(collection, item.Id, CollectionHold.Failed);
            return FailureTexts.Of(exception);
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

    private async Task ActivateAsync(ActivateEntry order, Guid profile, CancellationToken cancellationToken)
    {
        try
        {
            await edit.ExecuteAsync(order, profile, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
        }
    }
}
