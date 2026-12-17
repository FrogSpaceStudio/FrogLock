using System.Text.RegularExpressions;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Archives;
using FrogLock.PackageWorker.Jobs;

namespace FrogLock.PackageWorker.Vpk;

internal sealed record VpkMember(IReadOnlyList<string> Label, long Bytes, string Sha256, string? Spool);

internal sealed record VpkDirectoryFile(VpkMember File, VpkListing Listing);

internal sealed record VpkSet(VpkDirectoryFile Directory, IReadOnlyList<(int Index, VpkMember File)> Chunks, IReadOnlyList<int> Missing)
{
    public bool IsComplete => Missing.Count == 0;
}

internal static partial class ChunkGrouping
{
    private const string DirectorySuffix = "_dir.vpk";

    public static bool IsChunkName(string entryName) => ChunkName().IsMatch(entryName);

    public static (IReadOnlyList<VpkSet> Sets, IReadOnlyList<VpkMember> Orphans) Group(
        IReadOnlyList<VpkDirectoryFile> directories, IReadOnlyList<VpkMember> chunks)
    {
        var unclaimed = chunks.ToDictionary(chunk => Key(chunk.Label));
        var sets = new List<VpkSet>();
        foreach (var directory in directories.OrderBy(d => string.Join('\0', d.File.Label), StringComparer.Ordinal))
        {
            var present = new List<(int, VpkMember)>();
            var missing = new List<int>();
            foreach (var (index, extent) in directory.Listing.ChunkExtents)
            {
                if (ChunkLabel(directory.File.Label, index) is { } expected && unclaimed.Remove(Key(expected), out var chunk))
                {
                    if (chunk.Bytes < extent)
                    {
                        throw PackageStopException.Rejected(ProblemKind.CorruptVpk, chunk.Label);
                    }

                    present.Add((index, chunk));
                }
                else
                {
                    missing.Add(index);
                }
            }

            sets.Add(new VpkSet(directory, present, missing));
        }

        return (sets, chunks.Where(chunk => unclaimed.ContainsKey(Key(chunk.Label))).ToList());
    }

    private static string[]? ChunkLabel(IReadOnlyList<string> directoryLabel, int index)
    {
        if (directoryLabel.Count == 0 || !directoryLabel[^1].EndsWith(DirectorySuffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var name = directoryLabel[^1];
        return [.. directoryLabel.Take(directoryLabel.Count - 1), $"{name[..^DirectorySuffix.Length]}_{index:D3}.vpk"];
    }

    private static string Key(IReadOnlyList<string> label) =>
        string.Join('\0', label.Take(label.Count - 1).Append(EntryNamePolicy.CollisionKey(label[^1])));

    [GeneratedRegex(@"_(\d{3}|[1-9]\d{3,4})\.vpk$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChunkName();
}
