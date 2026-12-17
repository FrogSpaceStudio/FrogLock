using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public sealed class HashText : TemplatedControl
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<HashText, string?>(nameof(Value));

    public static readonly DirectProperty<HashText, string> AbbreviatedProperty =
        AvaloniaProperty.RegisterDirect<HashText, string>(nameof(Abbreviated), hash => hash.Abbreviated);

    private string _abbreviated = "";
    private Button? _copy;

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Abbreviated
    {
        get => _abbreviated;
        private set => SetAndRaise(AbbreviatedProperty, ref _abbreviated, value);
    }

    public static string Abbreviate(string? value) => value is { Length: > 12 } ? $"{value[..8]}…{value[^4..]}" : value ?? "";

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_copy is not null)
        {
            _copy.Click -= OnCopy;
        }

        _copy = e.NameScope.Find<Button>("PART_Copy");
        if (_copy is not null)
        {
            _copy.Click += OnCopy;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            Abbreviated = Abbreviate(Value);
            AutomationProperties.SetName(this, Localized.Format(Strings.Controls_Hash, Value));
        }
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (Value is { } value && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(value);
        }
    }
}
