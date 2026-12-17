namespace FrogLock.Core.Catalog;

public enum DescriptionBlockKind
{
    Paragraph,
    Heading,
    ListItem,
    Quote,

    Image,

    Rule,
}

[Flags]
public enum RunStyle
{
    None = 0,
    Strong = 1,
    Emphasis = 2,
    Underline = 4,
    Strike = 8,
    Code = 16,
}

public enum DescriptionColor
{
    None,
    Red,
    Orange,
    Yellow,
    Green,
    Blue,
    Purple,
    Pink,
}

public sealed record DescriptionRun(string Text, RunStyle Style = RunStyle.None, Uri? Link = null, DescriptionColor Color = DescriptionColor.None);

public sealed record DescriptionBlock(DescriptionBlockKind Kind, IReadOnlyList<DescriptionRun> Runs, Uri? Image = null, Uri? Link = null);

public sealed record ModDescription(IReadOnlyList<DescriptionBlock> Blocks, bool IsTruncated)
{
    public static ModDescription Empty { get; } = new([], false);

    public bool IsEmpty => Blocks.Count == 0;
}
