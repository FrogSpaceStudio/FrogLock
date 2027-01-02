using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed record InspectionReport(
    Sha256 Artifact,
    InspectorVersion Inspector,
    DateTimeOffset InspectedAt,
    InspectionVerdict Verdict,
    IReadOnlyList<InspectionProblem> Problems,
    IReadOnlyList<InspectedSet> Sets,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<NotAnalyzedEntry> NotAnalyzed)
{
    public string? Reader { get; init; }

    public InspectionOutcome Outcome => Verdict switch
    {
        InspectionVerdict.Rejected => InspectionOutcome.Rejected,
        InspectionVerdict.Incomplete => InspectionOutcome.Incomplete,
        _ => Findings.Any(finding => finding.RequiresReview) ? InspectionOutcome.ReviewRequired : InspectionOutcome.NoFindings,
    };
}

public enum InspectionVerdict
{
    Completed,

    Rejected,

    Incomplete,
}

public enum InspectionOutcome
{
    NoFindings,

    ReviewRequired,

    Incomplete,

    Rejected,
}

public sealed record InspectedSet(IReadOnlyList<InspectedFile> Files, IReadOnlyList<int> MissingChunks, int Entries)
{
    public bool IsComplete => MissingChunks.Count == 0;
}

public sealed record InspectedFile(IReadOnlyList<string> Label, int? Chunk, long Size, Sha256 Sha256);

public sealed record NotAnalyzedEntry(IReadOnlyList<string> Label, NotAnalyzedReason Reason);

public enum NotAnalyzedReason
{
    UnsupportedArchive,

    OrphanChunk,
}
