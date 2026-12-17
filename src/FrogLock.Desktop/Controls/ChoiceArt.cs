using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using FrogLock.Core.Settings;

namespace FrogLock.Desktop.Controls;

public sealed class ChoiceArt : TemplatedControl
{
    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<ChoiceArt, object?>(nameof(Value));

    public static readonly StyledProperty<string?> MarkProperty =
        AvaloniaProperty.Register<ChoiceArt, string?>(nameof(Mark));

    private static readonly string[] _kinds =
        [":theme-system", ":theme-dark", ":theme-light", ":adult-hide", ":adult-blur", ":adult-show", ":mark"];

    public ChoiceArt() => Show();

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string? Mark
    {
        get => GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == MarkProperty)
        {
            Show();
        }
    }

    private void Show()
    {
        var kind = Value switch
        {
            ThemePreference.System => ":theme-system",
            ThemePreference.Dark => ":theme-dark",
            ThemePreference.Light => ":theme-light",
            AdultContentPolicy.Hide => ":adult-hide",
            AdultContentPolicy.Blur => ":adult-blur",
            AdultContentPolicy.Show => ":adult-show",
            _ => ":mark",
        };
        foreach (var each in _kinds)
        {
            PseudoClasses.Set(each, each == kind);
        }
    }
}
