namespace FrogLock.Core.Deployment;

public sealed record ManagedManifest(string OperationId, IReadOnlyList<ManifestEntry> Files);

public sealed record ManifestEntry(string Path, string Sha256, FileIdentity Identity);

public readonly record struct FileIdentity(ulong Volume, ulong FileId, long Size, DateTime LastWriteUtc);
