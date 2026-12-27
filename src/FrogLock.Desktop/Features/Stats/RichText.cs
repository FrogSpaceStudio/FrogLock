using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace FrogLock.Desktop.Features.Stats;

public enum Tone
{
    Plain,

    Strong,

    Soft,

    Win,
    Loss,

    Good,
    Bad,

    Blue,
    Orange,
}

public sealed record RichPart(string Text, Tone Tone);

public sealed partial record RichText(IReadOnlyList<RichPart> Parts)
{
    public static RichText Empty { get; } = new([]);

    public static RichText Plain(string text) => new([new RichPart(text, Tone.Plain)]);

    public static RichText Of(string text, Tone tone) => new([new RichPart(text, tone)]);

    public static RichText Format(string format, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(arguments);
        var parts = new List<RichPart>();
        var from = 0;
        foreach (Match hole in Hole().Matches(format))
        {
            Add(parts, format[from..hole.Index], Tone.Plain);
            from = hole.Index + hole.Length;
            var argument = arguments[int.Parse(hole.Groups[1].ValueSpan, CultureInfo.InvariantCulture)];
            if (argument is RichText phrase)
            {
                parts.AddRange(phrase.Parts);
            }
            else
            {
                Add(parts, Convert.ToString(argument, CultureInfo.CurrentCulture) ?? "", Tone.Strong);
            }
        }

        Add(parts, format[from..], Tone.Plain);
        return new RichText(parts);
    }

    public static RichText operator +(RichText left, RichText right) => Add(left, right);

    public static RichText Add(RichText left, RichText right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new([.. left.Parts, .. right.Parts]);
    }

    public override string ToString() => string.Concat(Parts.Select(part => part.Text));

    private static void Add(List<RichPart> parts, string text, Tone tone)
    {
        if (text.Length > 0)
        {
            parts.Add(new RichPart(text, tone));
        }
    }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Hole();
}

public sealed class RichTextBlock : TextBlock
{
    public static readonly StyledProperty<RichText?> PhraseProperty = AvaloniaProperty.Register<RichTextBlock, RichText?>(nameof(Phrase));

    public RichText? Phrase
    {
        get => GetValue(PhraseProperty);
        set => SetValue(PhraseProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property != PhraseProperty)
        {
            return;
        }

        var inlines = new InlineCollection();
        foreach (var part in Phrase?.Parts ?? [])
        {
            var run = new Run(part.Text);
            run.Classes.Add(ClassOf(part.Tone));
            inlines.Add(run);
        }

        Inlines = inlines;
    }

    private static string ClassOf(Tone tone) => tone switch
    {
        Tone.Strong => "strong",
        Tone.Soft => "soft",
        Tone.Win => "win",
        Tone.Loss => "loss",
        Tone.Good => "good",
        Tone.Bad => "bad",
        Tone.Blue => "blue",
        Tone.Orange => "orange",
        _ => "plain",
    };
}
