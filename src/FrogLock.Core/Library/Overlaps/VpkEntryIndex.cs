using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public sealed record VpkEntryIndex
{
    private VpkEntryIndex(Sha256 directory, InspectorVersion inspector, IReadOnlyList<VpkEntry> entries, ProblemKind? problem)
    {
        Directory = directory;
        Inspector = inspector;
        Entries = entries;
        Problem = problem;
    }

    public Sha256 Directory { get; }

    public InspectorVersion Inspector { get; }

    public IReadOnlyList<VpkEntry> Entries { get; }

    public ProblemKind? Problem { get; }

    public bool IsIndexed => Problem is null;

    public static VpkEntryIndex Indexed(Sha256 directory, InspectorVersion inspector, IReadOnlyList<VpkEntry> entries) =>
        new(directory, inspector, entries, null);

    public static VpkEntryIndex NotIndexed(Sha256 directory, InspectorVersion inspector, ProblemKind problem) =>
        new(directory, inspector, [], problem);
}

public sealed record VpkEntry(string Path, uint Crc32, long Size);
