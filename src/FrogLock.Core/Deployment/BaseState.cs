namespace FrogLock.Core.Deployment;

public sealed record BaseState(ManagedManifest? Manifest, IReadOnlyList<ObservedFile> Files, ReadOnlyMemory<byte> GameInfo, string Build)
{
    public bool Reproduces(BaseState planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        return planned.Build == Build
            && planned.GameInfo.Span.SequenceEqual(GameInfo.Span)
            && planned.Manifest?.OperationId == Manifest?.OperationId
            && (planned.Manifest?.Files ?? []).ToHashSet().SetEquals(Manifest?.Files ?? [])
            && planned.Files.Select(file => (file.Path, file.Identity)).ToHashSet().SetEquals(Files.Select(file => (file.Path, file.Identity)));
    }
}

public sealed record ObservedFile(string Path, FileIdentity Identity, bool ContentChanged = false);
