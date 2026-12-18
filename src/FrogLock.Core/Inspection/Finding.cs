namespace FrogLock.Core.Inspection;

public sealed record Finding(IReadOnlyList<string> Label, FindingKind Kind, long Bytes)
{
    public bool RequiresReview => Kind switch
    {
        FindingKind.Other => false,
        FindingKind.GameLayout => !IsStyle,
        _ => true,
    };

    private bool IsStyle => Label.Count > 0
        && (Label[^1].EndsWith(".vcss_c", StringComparison.OrdinalIgnoreCase)
            || Label[^1].EndsWith(".vcss", StringComparison.OrdinalIgnoreCase)
            || Label[^1].EndsWith(".css", StringComparison.OrdinalIgnoreCase));
}

public enum FindingKind
{
    Script,

    Binary,

    GameScript,

    GameLayout,

    Other,
}
