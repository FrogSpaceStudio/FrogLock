namespace FrogLock.Core.Store;

public sealed record StoreUsage(long Artifacts, long Bytes, long Unreferenced, long UnreferencedBytes);
