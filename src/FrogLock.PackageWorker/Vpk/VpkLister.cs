using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Archives;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Limits;
using ValvePak;

namespace FrogLock.PackageWorker.Vpk;

internal sealed record VpkTreeFile(string Path, uint Crc32, long Bytes);

internal sealed record VpkListing(IReadOnlyList<VpkTreeFile> Files, IReadOnlyDictionary<int, long> ChunkExtents, IReadOnlyList<(string Path, FindingKind Kind, long Bytes)> Findings)
{
    public int Entries => Files.Count;
}

internal static class VpkLister
{
    private const string NeutralFileName = "input.vpk";

    public static VpkListing List(Stream vpk, IReadOnlyList<string> label, ExtractionBudget budget)
    {
        using var owned = vpk;
        var length = vpk.Length;
        using var package = new Package();
        List<PackageEntry> entries;
        try
        {
            package.SetFileName(NeutralFileName);
            package.Read(vpk);
            entries = package.Entries?.Values.SelectMany(group => group).ToList() ?? [];
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or PackageStopException))
        {
            throw PackageStopException.Rejected(ProblemKind.CorruptVpk, label);
        }

        budget.CountEntries(entries.Count, label);
        var inlineDataStart = (long)package.HeaderSize + package.TreeSize;
        var chunkExtents = new SortedDictionary<int, long>();
        var findings = new List<(string, FindingKind, long)>();
        foreach (var entry in entries)
        {
            var end = (long)entry.Offset + entry.Length;
            if (entry.ArchiveIndex == Package.DirectoryArchiveIndex)
            {
                if (inlineDataStart + end > length)
                {
                    throw PackageStopException.Rejected(ProblemKind.CorruptVpk, label);
                }
            }
            else if (entry.Length > 0)
            {
                chunkExtents[entry.ArchiveIndex] = Math.Max(chunkExtents.GetValueOrDefault(entry.ArchiveIndex), end);
            }

            if (MemberKinds.ClassifyVpkEntry(entry.TypeName) is { } kind)
            {
                findings.Add((entry.GetFullPath(), kind, entry.TotalLength));
            }
        }

        var files = entries.Select(entry => new VpkTreeFile(entry.GetFullPath(), entry.CRC32, entry.TotalLength)).ToList();
        return new VpkListing(files, chunkExtents, findings.OrderBy(finding => finding.Item1, StringComparer.Ordinal).ToList());
    }
}
