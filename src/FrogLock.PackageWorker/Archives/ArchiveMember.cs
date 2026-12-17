namespace FrogLock.PackageWorker.Archives;

internal readonly record struct ArchiveMember(IReadOnlyList<string> Label, long CompressedBytes, Stream Content);
