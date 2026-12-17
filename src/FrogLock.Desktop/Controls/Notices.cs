using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

namespace FrogLock.Desktop.Controls;

public sealed class Banner : TemplatedControl
{
    public static readonly StyledProperty<StatusTone> ToneProperty =
        AvaloniaProperty.Register<Banner, StatusTone>(nameof(Tone), StatusTone.Info);

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Banner, string?>(nameof(Text));

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<Banner, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<Banner, ICommand?>(nameof(ActionCommand));

    public static readonly StyledProperty<string?> SecondaryActionTextProperty =
        AvaloniaProperty.Register<Banner, string?>(nameof(SecondaryActionText));

    public static readonly StyledProperty<ICommand?> SecondaryActionCommandProperty =
        AvaloniaProperty.Register<Banner, ICommand?>(nameof(SecondaryActionCommand));

    public StatusTone Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public string? SecondaryActionText
    {
        get => GetValue(SecondaryActionTextProperty);
        set => SetValue(SecondaryActionTextProperty, value);
    }

    public ICommand? SecondaryActionCommand
    {
        get => GetValue(SecondaryActionCommandProperty);
        set => SetValue(SecondaryActionCommandProperty, value);
    }
}

public sealed class EmptyState : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Text));

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<EmptyState, ICommand?>(nameof(ActionCommand));

    public static readonly StyledProperty<object?> NoticeProperty =
        AvaloniaProperty.Register<EmptyState, object?>(nameof(Notice));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public object? Notice
    {
        get => GetValue(NoticeProperty);
        set => SetValue(NoticeProperty, value);
    }
}

public sealed class CapabilityNotice : TemplatedControl
{
    public static readonly StyledProperty<string?> ReasonProperty =
        AvaloniaProperty.Register<CapabilityNotice, string?>(nameof(Reason));

    public static readonly StyledProperty<string?> NextStepProperty =
        AvaloniaProperty.Register<CapabilityNotice, string?>(nameof(NextStep));

    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<CapabilityNotice, string?>(nameof(ActionText));

    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<CapabilityNotice, ICommand?>(nameof(ActionCommand));

    public string? Reason
    {
        get => GetValue(ReasonProperty);
        set => SetValue(ReasonProperty, value);
    }

    public string? NextStep
    {
        get => GetValue(NextStepProperty);
        set => SetValue(NextStepProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }
}
