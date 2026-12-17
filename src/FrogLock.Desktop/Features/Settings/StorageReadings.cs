using FrogLock.Core.Store;

namespace FrogLock.Desktop.Features.Settings;

public sealed record RegenerableCache(Func<long> Measure, Func<CancellationToken, Task<long>> Clear)
{
    public static RegenerableCache None { get; } = new(() => 0, _ => Task.FromResult(0L));
}

public sealed record StorageReadings(string DataRoot, Func<StoreUsage> Store, RegenerableCache Catalog, RegenerableCache Thumbnails, RegenerableCache VpkIndex);
