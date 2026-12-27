namespace FrogLock.Core.Catalog;

public sealed class CatalogSnapshots(ILocalCatalog local, TimeProvider time) : IDisposable
{
    public static readonly TimeSpan MinAge = TimeSpan.FromSeconds(2);

    private readonly Dictionary<CatalogSection, CatalogSnapshot> _current = [];
    private readonly Dictionary<CatalogSection, Task> _rebuilding = [];
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _building = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();

    public async Task<CatalogSnapshot> CurrentAsync(CatalogSection section, bool fresh, CancellationToken cancellationToken)
    {
        await _building.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var version = local.Version;
            var now = time.GetUtcNow();
            var known = Known(section);
            if (known is not null && (known.Version == version || (!fresh && now - known.BuiltAt < MinAge)))
            {
                return known;
            }

            CatalogSnapshot built;
            try
            {
                var content = await local.ReadAsync(section, cancellationToken).ConfigureAwait(false);
                var index = await Task.Run(() => CatalogIndex.Build(section, content.Items, content.Categories, known?.Index, content.CollectionHeroes, now, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                built = new CatalogSnapshot(index, content.State, version, now);
            }
            catch (CatalogStorageException)
            {
                built = new CatalogSnapshot(CatalogIndex.Build(section, [], [], cancellationToken: CancellationToken.None), new CatalogSyncState(section), version, now);
            }

            lock (_gate)
            {
                _current[section] = built;
            }

            return built;
        }
        finally
        {
            _building.Release();
        }
    }

    public Task<CatalogSnapshot> AvailableAsync(CatalogSection section, CancellationToken cancellationToken)
    {
        if (Known(section) is not { } known)
        {
            return CurrentAsync(section, fresh: false, cancellationToken);
        }

        if (known.Version != local.Version && time.GetUtcNow() - known.BuiltAt >= MinAge)
        {
            lock (_gate)
            {
                if (!_rebuilding.TryGetValue(section, out var running) || running.IsCompleted)
                {
                    _rebuilding[section] = RebuildAsync(section);
                }
            }
        }

        return Task.FromResult(known);
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _building.Dispose();
    }

    private CatalogSnapshot? Known(CatalogSection section)
    {
        lock (_gate)
        {
            return _current.GetValueOrDefault(section);
        }
    }

    private async Task RebuildAsync(CatalogSection section)
    {
        try
        {
            var lifetime = _lifetime.Token;
            await Task.Run(() => CurrentAsync(section, fresh: false, lifetime), lifetime).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}

public sealed record CatalogSnapshot(CatalogIndex Index, CatalogSyncState State, long Version, DateTimeOffset BuiltAt)
{
    public CatalogCoverage Coverage => Index.Count == 0
        ? CatalogCoverage.None with { ProviderTotal = State.ProviderTotal, SyncedAt = State.SyncedAt }
        : new CatalogCoverage(State.Complete ? CoverageState.Complete : CoverageState.Partial, Index.Count, State.ProviderTotal, State.SyncedAt);
}
