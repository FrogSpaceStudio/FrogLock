using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Controls;

public enum StatusKind
{
    Applied,
    Pending,
    Prepared,
    InProgress,
    ReviewRequired,
    AwaitingSelection,
    UpdateAvailable,
    ChangedOutside,
    MissingContent,
    MissingFromGame,
    Unchecked,
    Unmounted,
    Failed,
    Offline,
}

public enum StatusTone
{
    Neutral,
    Ok,
    Warn,
    Danger,
    Info,
}

public sealed class StatusPill : TemplatedControl
{
    public static readonly StyledProperty<StatusKind> KindProperty =
        AvaloniaProperty.Register<StatusPill, StatusKind>(nameof(Kind));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<StatusPill, string?>(nameof(Text));

    public static readonly AttachedProperty<bool> IsOnStrongToneProperty =
        AvaloniaProperty.RegisterAttached<StatusPill, Control, bool>(nameof(IsOnStrongTone), inherits: true);

    public static readonly DirectProperty<StatusPill, StatusTone> ToneProperty =
        AvaloniaProperty.RegisterDirect<StatusPill, StatusTone>(nameof(Tone), pill => pill.Tone);

    public static readonly DirectProperty<StatusPill, string> DisplayTextProperty =
        AvaloniaProperty.RegisterDirect<StatusPill, string>(nameof(DisplayText), pill => pill.DisplayText);

    private StatusTone _tone = ToneOf(StatusKind.Applied);
    private string _displayText = TextOf(StatusKind.Applied);

    public StatusPill() =>
        ActualThemeVariantChanged += (_, _) => PseudoClasses.Set(":high-contrast", HighContrast.Is(ActualThemeVariant));

    public StatusKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsOnStrongTone
    {
        get => GetValue(IsOnStrongToneProperty);
        set => SetValue(IsOnStrongToneProperty, value);
    }

    public StatusTone Tone
    {
        get => _tone;
        private set => SetAndRaise(ToneProperty, ref _tone, value);
    }

    public string DisplayText
    {
        get => _displayText;
        private set => SetAndRaise(DisplayTextProperty, ref _displayText, value);
    }

    public static bool GetIsOnStrongTone(Control control) => control.GetValue(IsOnStrongToneProperty);

    public static void SetIsOnStrongTone(Control control, bool value) => control.SetValue(IsOnStrongToneProperty, value);

    public static StatusTone ToneOf(StatusKind kind) => kind switch
    {
        StatusKind.Applied => StatusTone.Ok,
        StatusKind.Pending or StatusKind.ReviewRequired or StatusKind.AwaitingSelection or StatusKind.ChangedOutside => StatusTone.Warn,
        StatusKind.MissingContent or StatusKind.MissingFromGame or StatusKind.Failed => StatusTone.Danger,
        StatusKind.InProgress or StatusKind.UpdateAvailable => StatusTone.Info,
        _ => StatusTone.Neutral,
    };

    public static string TextOf(StatusKind kind) => kind switch
    {
        StatusKind.Applied => Strings.Controls_Applied2,
        StatusKind.Pending => Strings.Controls_Pending,
        StatusKind.Prepared => Strings.Controls_Prepared,
        StatusKind.InProgress => Strings.Common_InProgress,
        StatusKind.ReviewRequired => Strings.Common_ReviewRequired,
        StatusKind.AwaitingSelection => Strings.Controls_AwaitingSelection,
        StatusKind.UpdateAvailable => Strings.Common_UpdateAvailable,
        StatusKind.ChangedOutside => Strings.Common_ChangedOutside,
        StatusKind.MissingContent => Strings.Controls_MissingContent,
        StatusKind.MissingFromGame => Strings.Controls_MissingFromGame2,
        StatusKind.Unchecked => Strings.Common_NotChecked2,
        StatusKind.Unmounted => Strings.Common_Unmounted,
        StatusKind.Failed => Strings.Common_Failed,
        StatusKind.Offline => Strings.Controls_Offline,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty || change.Property == TextProperty)
        {
            Tone = ToneOf(Kind);
            DisplayText = Text ?? TextOf(Kind);
        }
    }
}
