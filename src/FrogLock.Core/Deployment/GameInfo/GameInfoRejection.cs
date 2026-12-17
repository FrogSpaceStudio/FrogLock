using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment.GameInfo;

public sealed record GameInfoRejection(GameInfoRejectionKind Kind, int Line, Failure Detail)
{
    internal static GameInfoRejection At(GameInfoRejectionKind kind, int line, FailureCode problem, string? subject = null, long? limit = null) =>
        new(kind, line, new Failure(problem) { Number = line > 0 ? line : null, Subject = subject, Limit = limit });
}

public enum GameInfoRejectionKind
{
    TooLarge,

    TooDeep,

    UnbalancedBraces,

    UnbalancedQuotes,

    Malformed,

    SearchPathsMissing,

    SearchPathsDuplicated,

    AnchorMissing,

    MarkersUnpaired,

    UnknownMarker,

    BlockMisplaced,
}
