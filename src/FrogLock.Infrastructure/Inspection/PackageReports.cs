using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library.Overlaps;
using Wire = FrogLock.Contracts.Ipc.V1;

namespace FrogLock.Infrastructure.Inspection;

internal static class PackageReports
{
    public static InspectionReport ToInspection(Wire.PackageReport report, Sha256 artifact, InspectorVersion inspector, DateTimeOffset inspectedAt) => new(
        artifact,
        inspector,
        inspectedAt,
        report.Verdict switch
        {
            Wire.PackageVerdict.Completed => InspectionVerdict.Completed,
            Wire.PackageVerdict.Rejected => InspectionVerdict.Rejected,
            _ => InspectionVerdict.Incomplete,
        },
        [.. report.Problems.Select(problem => new InspectionProblem(Same<ProblemKind>(problem.Kind), [.. problem.Label]))],
        [.. report.Sets.Select(set => new InspectedSet([.. Files(set).Select(ToFile)], [.. set.MissingChunks], set.Entries))],
        [.. report.Findings.Select(finding => new Finding([.. finding.Label], Same<FindingKind>(finding.Kind), finding.Bytes))],
        [.. report.NotAnalyzed.Select(entry => new NotAnalyzedEntry([.. entry.Label], Same<NotAnalyzedReason>(entry.Reason)))])
    {
        Reader = report.Reader,
    };

    public static VpkEntryIndex ToIndex(Wire.VpkIndexReport report, Sha256 directory, InspectorVersion inspector) =>
        report.Verdict == Wire.PackageVerdict.Completed
            ? VpkEntryIndex.Indexed(directory, inspector, [.. report.Entries.Select(entry => new VpkEntry(entry.Path, entry.Crc32, entry.Bytes))])
            : VpkEntryIndex.NotIndexed(directory, inspector, Same<ProblemKind>(report.Problems[0].Kind));

    public static IEnumerable<(int? Chunk, Wire.VpkFileReport File)> Files(Wire.VpkSetReport set) =>
        set.Chunks.Select(chunk => ((int?)chunk.Index, chunk.File)).Prepend((null, set.Directory));

    internal static TCore Same<TCore>(Enum wire)
        where TCore : struct, Enum => Enum.Parse<TCore>(wire.ToString());

    private static InspectedFile ToFile((int? Chunk, Wire.VpkFileReport File) member) =>
        new([.. member.File.Label], member.Chunk, member.File.Bytes, Sha256.Parse(member.File.Sha256));
}
