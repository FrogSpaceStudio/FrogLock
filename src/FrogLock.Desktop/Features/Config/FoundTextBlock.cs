using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace FrogLock.Desktop.Features.Config;

public sealed class FoundTextBlock : TextBlock
{
    public static readonly StyledProperty<FoundText?> FoundProperty = AvaloniaProperty.Register<FoundTextBlock, FoundText?>(nameof(Found));

    public FoundText? Found
    {
        get => GetValue(FoundProperty);
        set => SetValue(FoundProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property != FoundProperty)
        {
            return;
        }

        var inlines = new InlineCollection();
        foreach (var (text, isMatch) in new[] { (Found?.Before, false), (Found?.Match, true), (Found?.After, false) })
        {
            if (!string.IsNullOrEmpty(text))
            {
                var run = new Run(ConVarTexts.Breakable(text));
                run.Classes.Set("match", isMatch);
                inlines.Add(run);
            }
        }

        Inlines = inlines;
    }
}
