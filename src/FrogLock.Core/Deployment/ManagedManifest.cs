using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment;

public sealed record ManagedManifest(string OperationId, IReadOnlyList<ManifestEntry> Files)
{
    public IEnumerable<Sha256> Artifacts => Files.Select(file => Sha256.TryParse(file.Sha256, out var artifact) ? artifact : null).OfType<Sha256>();

    public IReadOnlyDictionary<Sha256, long> BytesByArtifact()
    {
        var bytes = new Dictionary<Sha256, long>();
        foreach (var file in Files)
        {
            if (Sha256.TryParse(file.Sha256, out var artifact))
            {
                bytes[artifact] = bytes.GetValueOrDefault(artifact) + file.Identity.Size;
            }
        }

        return bytes;
    }
}

public sealed record ManifestEntry(string Path, string Sha256, FileIdentity Identity);

public readonly record struct FileIdentity(ulong Volume, ulong FileId, long Size, DateTime LastWriteUtc);
