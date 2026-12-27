namespace FrogLock.Core.Catalog;

public enum CatalogSyncResult
{
    Skipped,

    Waiting,

    Complete,

    Incomplete,

    Stopped,

    NeedsFullPass,
}

public sealed record CatalogSyncOutcome(CatalogSyncState State, CatalogSyncResult Result);

public sealed record CatalogSyncProgress(CatalogSection Section, int Seen, int Total)
{
    public bool TreeChanged { get; init; }
}

public sealed class SyncCatalog : IDisposable
{
    public const int PerPage = ProviderListing.MaxPerPage;

    public const int MaxRereads = 20;

    public const int MaxIncrementalPages = 60;

    public const int MaxCandidates = 200;

    public const double MaxCandidateShare = 0.05;

    public const int ProbeBatch = 10;

    public const int MaxProbeRequests = 50;

    public const int MaxCategoryRequests = 60;

    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan FullEvery = TimeSpan.FromDays(7);

    public static readonly TimeSpan CollectionsEvery = TimeSpan.FromDays(1);

    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(15);

    public static IReadOnlyList<TimeSpan> LimitedWaits { get; } = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    public static readonly TimeSpan FullSpread = TimeSpan.FromDays(1);

    public const double WaitSpread = 0.25;

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ICatalogProvider _provider;
    private readonly ILocalCatalog _local;
    private readonly CatalogAccess _access;
    private readonly TimeProvider _time;
    private readonly Func<double> _random;

    public SyncCatalog(ICatalogProvider provider, ILocalCatalog local, CatalogAccess access, TimeProvider time, Func<double>? random = null)
    {
        _provider = provider;
        _local = local;
        _access = access;
        _time = time;
        _random = random ?? Random.Shared.NextDouble;
    }


    public void Dispose() => _one.Dispose();

    public Task<CatalogSyncOutcome> ExecuteAsync(CatalogSection section, bool force, IProgress<CatalogSyncProgress>? progress, CancellationToken cancellationToken) =>
        RunAsync(section, progress, (pass, state) => SyncAsync(pass, state, section, force, cancellationToken), cancellationToken);

    public Task<CatalogSyncOutcome> ReadHeroesAsync(CancellationToken cancellationToken) =>
        RunAsync(CatalogSection.Mod, progress: null, (pass, state) => pass.HeroesAsync(state), cancellationToken);

    private async Task<CatalogSyncOutcome> RunAsync(CatalogSection section, IProgress<CatalogSyncProgress>? progress,
        Func<Pass, CatalogSyncState, Task<CatalogSyncOutcome>> work, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _local.ReadStateAsync(section, cancellationToken).ConfigureAwait(false);
            if (_access.Blocked() is not null)
            {
                return new CatalogSyncOutcome(state, CatalogSyncResult.Stopped);
            }

            if (state.ResumeAt is { } resume && resume > _time.GetUtcNow())
            {
                return new CatalogSyncOutcome(state, CatalogSyncResult.Waiting);
            }

            var pass = new Pass(this, section, progress, cancellationToken);
            try
            {
                return await work(pass, state).ConfigureAwait(false);
            }
            catch (CatalogUnavailableException exception)
            {
                return await pass.StopAsync(exception.Failure).ConfigureAwait(false);
            }
            catch (CatalogStorageException)
            {
                var saved = await TryReadStateAsync(section, state, cancellationToken).ConfigureAwait(false);
                return new CatalogSyncOutcome(saved with { Stopped = CatalogSyncStop.WriteFailed }, CatalogSyncResult.Stopped);
            }
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<CatalogSyncOutcome> SyncAsync(Pass pass, CatalogSyncState state, CatalogSection section, bool force, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var collections = section == CatalogSection.Collection;
        if (!force && !state.FullInProgress && state.SyncedAt is { } synced && now - synced < (collections ? CollectionsEvery : MinInterval))
        {
            return new CatalogSyncOutcome(state, CatalogSyncResult.Skipped);
        }

        var canIncrement = !collections && state.Complete && state.Watermark is not null && state.FullCompletedAt is not null;
        var full = state.FullInProgress || !canIncrement || now >= (state.FullDueAt ?? state.FullCompletedAt!.Value + FullEvery);

        var mayStartFull = force || collections || _access.AutomaticFullPass || state.FullInProgress;
        if (full && !mayStartFull)
        {
            if (!canIncrement)
            {
                return new CatalogSyncOutcome(await pass.CategoriesIfMissingAsync(state).ConfigureAwait(false), CatalogSyncResult.NeedsFullPass);
            }

            full = false;
        }

        if (!full && await pass.IncrementalAsync(state).ConfigureAwait(false) is { } incremental)
        {
            return incremental;
        }

        if (!mayStartFull)
        {
            return new CatalogSyncOutcome(await _local.ReadStateAsync(section, cancellationToken).ConfigureAwait(false), CatalogSyncResult.NeedsFullPass);
        }

        return await pass.FullAsync(await _local.ReadStateAsync(section, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private async Task<CatalogSyncState> TryReadStateAsync(CatalogSection section, CatalogSyncState fallback, CancellationToken cancellationToken)
    {
        try
        {
            return await _local.ReadStateAsync(section, cancellationToken).ConfigureAwait(false);
        }
        catch (CatalogStorageException)
        {
            return fallback;
        }
    }

    private sealed class Pass(SyncCatalog sync, CatalogSection section, IProgress<CatalogSyncProgress>? progress, CancellationToken cancellationToken)
    {
        private CatalogSyncState _state = new(section);

        public async Task<CatalogSyncOutcome?> IncrementalAsync(CatalogSyncState state)
        {
            _state = state;
            var cutoff = state.Watermark!.Value - Overlap;
            var watermark = state.Watermark.Value;
            for (var page = 1; ; page++)
            {
                if (page > MaxIncrementalPages)
                {
                    return null;
                }

                var listing = await sync._provider.ListAsync(section, CatalogSort.Updated, page, PerPage, cancellationToken).ConfigureAwait(false);
                watermark = Max(listing.Items.Max(item => item.Updated), watermark);
                _state = _state with { ProviderTotal = listing.TotalCount };
                await sync._local.SaveAsync(_state, listing, seenInRun: false, cancellationToken).ConfigureAwait(false);
                if (listing.IsLastPage || listing.Items.Count == 0 || listing.Items[^1].Updated is not { } last || last < cutoff)
                {
                    break;
                }
            }

            _state = _state with { Watermark = watermark, SyncedAt = sync._time.GetUtcNow(), Limits = 0, Stopped = null, ResumeAt = null };
            await sync._local.SaveAsync(_state, null, seenInRun: false, cancellationToken).ConfigureAwait(false);
            await CategoriesAsync(renew: false).ConfigureAwait(false);
            return new CatalogSyncOutcome(_state, _state.Complete ? CatalogSyncResult.Complete : CatalogSyncResult.Incomplete);
        }

        public async Task<CatalogSyncOutcome> FullAsync(CatalogSyncState state)
        {
            _state = state;
            if (_state.FullInProgress)
            {
                await ResumeAsync().ConfigureAwait(false);
            }

            var starts = !_state.FullInProgress;
            if (starts)
            {
                _state = _state with
                {
                    RunId = _state.RunId + 1,
                    NextPage = 1,
                    LastPageIds = [],
                    FirstTotal = 0,
                    LastTotal = 0,
                    Rereads = 0,
                    Discarded = 0,
                    FullStartedAt = sync._time.GetUtcNow(),
                    Stopped = null,
                };
                await sync._local.SaveAsync(_state, null, seenInRun: true, cancellationToken).ConfigureAwait(false);
            }

            await CategoriesAsync(renew: starts).ConfigureAwait(false);

            var watermark = _state.Watermark;
            for (var page = _state.NextPage; ; page++)
            {
                var listing = await ListAsync(page).ConfigureAwait(false);
                if (page > 1 && listing.TotalCount < _state.LastTotal && _state.Rereads < MaxRereads)
                {
                    var previous = await ListAsync(page - 1).ConfigureAwait(false);
                    _state = _state with { Rereads = _state.Rereads + 1, Discarded = _state.Discarded + previous.Discarded };
                    await sync._local.SaveAsync(_state, previous, seenInRun: true, cancellationToken).ConfigureAwait(false);
                    watermark = Max(watermark, previous.Items.Max(item => item.Updated));
                }

                watermark = Max(watermark, listing.Items.Max(item => item.Updated));
                _state = _state with
                {
                    NextPage = page + 1,
                    LastPageIds = [.. listing.Items.Select(item => item.Id.Id)],
                    FirstTotal = _state.FirstTotal == 0 ? listing.TotalCount : _state.FirstTotal,
                    LastTotal = listing.TotalCount,
                    ProviderTotal = listing.TotalCount,
                    Discarded = _state.Discarded + listing.Discarded,
                    Watermark = watermark,
                };
                await sync._local.SaveAsync(_state, listing, seenInRun: true, cancellationToken).ConfigureAwait(false);
                progress?.Report(new CatalogSyncProgress(section, Math.Min(page * PerPage, listing.TotalCount), listing.TotalCount));
                if (listing.IsLastPage || listing.Items.Count == 0)
                {
                    break;
                }
            }

            var first = await ListAsync(1).ConfigureAwait(false);
            _state = _state with { Discarded = _state.Discarded + first.Discarded, ProviderTotal = first.TotalCount, Watermark = Max(watermark, first.Items.Max(item => item.Updated)) };
            await sync._local.SaveAsync(_state, first, seenInRun: true, cancellationToken).ConfigureAwait(false);
            var seen = await sync._local.CountSeenAsync(section, _state.RunId, cancellationToken).ConfigureAwait(false);
            var complete = _state.Discarded == 0 && seen >= first.TotalCount;
            var now = sync._time.GetUtcNow();
            var started = _state.FullStartedAt ?? now;
            var firstTotal = _state.FirstTotal;
            _state = _state with
            {
                NextPage = 0,
                LastPageIds = [],
                Complete = complete,
                FullCompletedAt = complete ? now : _state.FullCompletedAt,
                FullDueAt = complete ? now + FullEvery + (FullSpread * sync._random()) : _state.FullDueAt,
                SyncedAt = now,
                Limits = 0,
                ResumeAt = null,
                Stopped = null,
            };
            await sync._local.SaveAsync(_state, null, seenInRun: true, cancellationToken).ConfigureAwait(false);
            progress?.Report(new CatalogSyncProgress(section, seen, first.TotalCount));
            if (complete)
            {
                await ReconcileAsync(first, firstTotal, started).ConfigureAwait(false);
            }

            return new CatalogSyncOutcome(_state, complete ? CatalogSyncResult.Complete : CatalogSyncResult.Incomplete);
        }

        public async Task<CatalogSyncOutcome> StopAsync(CatalogFailure failure)
        {
            var now = sync._time.GetUtcNow();
            var wait = LimitedWaits[Math.Min(_state.Limits, LimitedWaits.Count - 1)];
            _state = failure.Kind switch
            {
                CatalogFailureKind.Limited => _state with
                {
                    Stopped = CatalogSyncStop.Limited,
                    Limits = _state.Limits + 1,
                    ResumeAt = Max(failure.RetryAt, now + wait) + (wait * WaitSpread * sync._random()),
                },
                CatalogFailureKind.Offline => _state with { Stopped = CatalogSyncStop.Offline },
                CatalogFailureKind.ConsentDenied =>
                    _state with { Stopped = CatalogSyncStop.Blocked },
                _ => _state with { Stopped = CatalogSyncStop.InvalidResponse },
            };
            try
            {
                await sync._local.SaveAsync(_state, null, seenInRun: true, cancellationToken).ConfigureAwait(false);
            }
            catch (CatalogStorageException)
            {
                _state = _state with { Stopped = CatalogSyncStop.WriteFailed };
            }

            return new CatalogSyncOutcome(_state, CatalogSyncResult.Stopped);
        }

        private async Task ResumeAsync()
        {
            var last = _state.NextPage - 1;
            if (last < 1 || _state.LastPageIds is not { Count: > 0 } fingerprint)
            {
                return;
            }

            var again = await ListAsync(last).ConfigureAwait(false);
            if (!again.Items.Any(item => fingerprint.Contains(item.Id.Id)))
            {
                _state = _state with { NextPage = 0 };
                return;
            }

            _state = _state with { Discarded = _state.Discarded + again.Discarded, LastPageIds = [.. again.Items.Select(item => item.Id.Id)] };
            await sync._local.SaveAsync(_state, again, seenInRun: true, cancellationToken).ConfigureAwait(false);
        }

        private Task<ProviderListing> ListAsync(int page) => sync._provider.ListAsync(section, CatalogSort.Newest, page, PerPage, cancellationToken);

        public async Task<CatalogSyncState> CategoriesIfMissingAsync(CatalogSyncState state)
        {
            _state = state with { Stopped = null };
            await CategoriesAsync(renew: false).ConfigureAwait(false);
            return _state;
        }

        public async Task<CatalogSyncOutcome> HeroesAsync(CatalogSyncState state)
        {
            _state = state with { Stopped = null };
            return await CategoriesAsync(renew: false, heroesOnly: true).ConfigureAwait(false)
                ? new CatalogSyncOutcome(_state, _state.Complete ? CatalogSyncResult.Complete : CatalogSyncResult.Incomplete)
                : new CatalogSyncOutcome(_state with { Stopped = CatalogSyncStop.InvalidResponse }, CatalogSyncResult.Stopped);
        }

        private async Task<bool> CategoriesAsync(bool renew, bool heroesOnly = false)
        {
            if (section == CatalogSection.Collection)
            {
                return true;
            }

            var saved = (await sync._local.ReadAsync(section, cancellationToken).ConfigureAwait(false)).Categories;
            var whole = saved.Count > 0 && _state.UnreadCategories is null;
            if (whole && !renew)
            {
                return true;
            }

            List<CatalogCategory> tree = whole ? [] : [.. saved];
            List<long?> pending = tree.Count == 0 ? [null] : [.. _state.UnreadCategories!.Select(id => (long?)id)];
            if (heroesOnly)
            {
                pending = [.. pending.OrderByDescending(id => LeadsToHeroes(tree, id))];
            }

            for (var requests = 0; pending.Count > 0 && requests < MaxCategoryRequests && (!heroesOnly || LeadsToHeroes(tree, pending[0])); requests++)
            {
                var parent = pending[0];
                pending.RemoveAt(0);
                IReadOnlyList<ProviderCategory> children;
                try
                {
                    children = await sync._provider.GetCategoriesAsync(section, parent, cancellationToken).ConfigureAwait(false);
                }
                catch (CatalogUnavailableException exception) when (exception.Failure.Kind is CatalogFailureKind.InvalidResponse or CatalogFailureKind.NotFound)
                {
                    if (parent is not null && !whole)
                    {
                        pending.Add(parent);
                        await SaveTreeAsync(tree, pending).ConfigureAwait(false);
                    }

                    return false;
                }

                foreach (var child in children.Where(child => !tree.Any(known => known.Id == child.Category.Id)).ToList())
                {
                    tree.Add(child.Category);
                    if (child.Children is not 0)
                    {
                        pending.Insert(CatalogTag.IsRoot(child.Category, CatalogKind.Skin) ? 0 : pending.Count, child.Category.Id);
                    }
                }

                if (!whole && tree.Count > 0)
                {
                    await SaveTreeAsync(tree, pending).ConfigureAwait(false);
                    if (LeadsToHeroes(tree, parent))
                    {
                        progress?.Report(new CatalogSyncProgress(section, 0, 0) { TreeChanged = true });
                    }
                }
            }

            if (whole && tree.Count > 0)
            {
                await SaveTreeAsync(tree, pending).ConfigureAwait(false);
            }

            return true;
        }

        private static bool LeadsToHeroes(List<CatalogCategory> tree, long? parent) =>
            parent is null || tree.Any(category => category.Id == parent && CatalogTag.IsRoot(category, CatalogKind.Skin));

        private async Task SaveTreeAsync(List<CatalogCategory> tree, List<long?> unread)
        {
            _state = _state with { UnreadCategories = unread.Count == 0 ? null : [.. unread.OfType<long>()] };
            await sync._local.SaveCategoriesAsync(_state, tree, cancellationToken).ConfigureAwait(false);
        }

        private async Task ReconcileAsync(ProviderListing first, int firstTotal, DateTimeOffset started)
        {
            var candidates = await sync._local.UnseenAsync(section, _state.RunId, started, MaxCandidates + 1, cancellationToken).ConfigureAwait(false);
            var total = first.TotalCount;
            var suspicious = candidates.Count > MaxCandidates || candidates.Count > total * MaxCandidateShare
                || first.Items.Count == 0 || total < firstTotal * (1 - MaxCandidateShare);
            if (candidates.Count == 0 || suspicious)
            {
                return;
            }

            if (section == CatalogSection.Collection)
            {
                await sync._local.SetAvailabilityAsync(section, [.. candidates.Select(id => new ProviderItemStatus(id, AvailabilityState.Unavailable))],
                    sync._time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                return;
            }

            var requests = 0;
            foreach (var batch in candidates.Chunk(ProbeBatch))
            {
                if (requests >= MaxProbeRequests)
                {
                    break;
                }

                var statuses = new List<ProviderItemStatus>();
                try
                {
                    requests++;
                    statuses.AddRange(await sync._provider.ProbeAsync(section, batch, cancellationToken).ConfigureAwait(false));
                }
                catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.InvalidResponse)
                {
                    foreach (var id in batch)
                    {
                        if (requests >= MaxProbeRequests)
                        {
                            break;
                        }

                        requests++;
                        if (await ProfileStatusAsync(id).ConfigureAwait(false) is { } status)
                        {
                            statuses.Add(status);
                        }
                    }
                }
                catch (CatalogUnavailableException)
                {
                    return;
                }

                await sync._local.SetAvailabilityAsync(section, statuses, sync._time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<ProviderItemStatus?> ProfileStatusAsync(long id)
        {
            try
            {
                await sync._provider.GetProfileAsync(new ProviderItemId(CatalogProvider.GameBanana, section, id), cancellationToken).ConfigureAwait(false);
                return new ProviderItemStatus(id, AvailabilityState.Available);
            }
            catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.NotFound)
            {
                return new ProviderItemStatus(id, AvailabilityState.Unavailable);
            }
            catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.Retired)
            {
                return new ProviderItemStatus(id, AvailabilityState.Retired);
            }
            catch (CatalogUnavailableException)
            {
                return null;
            }
        }

        private static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

        private static DateTimeOffset Max(DateTimeOffset? a, DateTimeOffset b) => a is { } value && value > b ? value : b;
    }
}
