using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace FrogLock.Desktop.Controls;

public sealed partial class ColumnLabel : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override Size MeasureOverride(Size availableSize) => base.MeasureOverride(Roomy(availableSize));

    protected override Size ArrangeOverride(Size finalSize)
    {
        base.ArrangeOverride(Roomy(finalSize));
        return finalSize;
    }

    private Size Roomy(Size size) => size.WithWidth(Math.Max(size.Width, WidestWord()));

    private double WidestWord()
    {
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        return Word().Matches(Text ?? "").Select(word =>
        {
            using var layout = new TextLayout(word.Value, typeface, FontSize, null);
            return Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
        }).DefaultIfEmpty(0).Max();
    }

    [GeneratedRegex(@"[\p{IsBasicLatin}\p{IsLatin-1Supplement}\p{IsLatinExtended-A}\p{IsCyrillic}-[\s/]]+/?")]
    private static partial Regex Word();
}
