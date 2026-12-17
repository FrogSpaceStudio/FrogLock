using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls;

public static partial class Figures
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>(nameof(TextBlock.Text), typeof(Figures));

    static Figures() => TextProperty.Changed.AddClassHandler<TextBlock>(OnTextChanged);

    public static string? GetText(TextBlock element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(TextProperty);
    }

    public static void SetText(TextBlock element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(TextProperty, value);
    }

    private static void OnTextChanged(TextBlock block, AvaloniaPropertyChangedEventArgs e)
    {
        var text = e.NewValue as string ?? "";
        var mono = Application.Current?.TryFindResource("MonoFamily", out var family) == true ? family as FontFamily : null;
        var inlines = new InlineCollection();
        var at = 0;
        foreach (Match figure in Figure().Matches(text))
        {
            if (figure.Index > at)
            {
                inlines.Add(new Run(text[at..figure.Index]));
            }

            var run = new Run(figure.Value);
            if (mono is not null)
            {
                run.FontFamily = mono;
            }

            inlines.Add(run);
            at = figure.Index + figure.Length;
        }

        if (at < text.Length)
        {
            inlines.Add(new Run(text[at..]));
        }

        block.Inlines = inlines;
        AutomationProperties.SetName(block, text);
    }

    [GeneratedRegex(@"\d+(?:[.,  ]\d+)*")]
    private static partial Regex Figure();
}
