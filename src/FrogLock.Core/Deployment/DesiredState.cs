using System.Globalization;

namespace FrogLock.Core.Deployment;

public sealed record DesiredState(IReadOnlyList<DesiredSet> Global, IReadOnlyList<DesiredSet> Profile)
{
    public IReadOnlyList<DesiredSet> SetsOf(Layer layer) => layer == Layer.Global ? Global : Profile;
}

public sealed record DesiredSet(string SetId, bool Approved, IReadOnlyList<DesiredFile> Files);

public sealed record DesiredFile(VpkPart Part, string Sha256, long Size, bool InStore);

public readonly record struct VpkPart(int? Chunk)
{
    public static VpkPart Directory { get; } = new(null);

    public string Suffix => Chunk is { } chunk ? chunk.ToString("000", CultureInfo.InvariantCulture) : "dir";

    internal int Order => Chunk ?? -1;

    public static VpkPart ChunkAt(int chunk) => new(chunk);
}
