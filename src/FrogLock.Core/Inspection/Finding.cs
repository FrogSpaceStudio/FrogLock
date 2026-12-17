namespace FrogLock.Core.Inspection;

public sealed record Finding(IReadOnlyList<string> Label, FindingKind Kind, long Bytes)
{
    public bool RequiresReview => Kind != FindingKind.Other;
}

public enum FindingKind
{
    Script,

    Binary,

    GameScript,

    GameLayout,

    Other,
}
