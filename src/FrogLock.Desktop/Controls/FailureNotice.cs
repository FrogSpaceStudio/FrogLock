using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public sealed class FailureNotice : TemplatedControl
{
    public static readonly StyledProperty<FailureNoticeModel?> NoticeProperty =
        AvaloniaProperty.Register<FailureNotice, FailureNoticeModel?>(nameof(Notice));

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<FailureNotice, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly DirectProperty<FailureNotice, string?> CodesProperty =
        AvaloniaProperty.RegisterDirect<FailureNotice, string?>(nameof(Codes), notice => notice.Codes);

    public static readonly DirectProperty<FailureNotice, string?> AdviceProperty =
        AvaloniaProperty.RegisterDirect<FailureNotice, string?>(nameof(Advice), notice => notice.Advice);

    public static readonly DirectProperty<FailureNotice, string> CopyTextProperty =
        AvaloniaProperty.RegisterDirect<FailureNotice, string>(nameof(CopyText), notice => notice.CopyText);

    private static readonly TimeSpan _said = TimeSpan.FromSeconds(2);

    private string? _codes;
    private string? _advice;
    private string _copyText = Strings.Notice_CopyReport;
    private Button? _copy;
    private IDisposable? _saying;

    public FailureNoticeModel? Notice
    {
        get => GetValue(NoticeProperty);
        set => SetValue(NoticeProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public string? Codes
    {
        get => _codes;
        private set => SetAndRaise(CodesProperty, ref _codes, value);
    }

    public string? Advice
    {
        get => _advice;
        private set => SetAndRaise(AdviceProperty, ref _advice, value);
    }

    public string CopyText
    {
        get => _copyText;
        private set => SetAndRaise(CopyTextProperty, ref _copyText, value);
    }

    public Task CopyAsync() => CopyAsync(TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? clipboard.SetTextAsync : null);

    internal async Task CopyAsync(Func<string, Task>? copy)
    {
        var copied = false;
        if (Notice is { } notice && copy is not null)
        {
            try
            {
                await copy(notice.Report);
                copied = true;
            }
#pragma warning disable CA1031
            catch (Exception)
#pragma warning restore CA1031
            {
                copied = false;
            }
        }

        Say(copied ? Strings.Notice_Copied : Strings.Notice_NotCopied);
    }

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
        if (change.Property == NoticeProperty)
        {
            (Codes, Advice) = (Notice?.Codes, Notice?.Advice);
            if (BindingOperations.GetBindingExpressionBase(this, IsOpenProperty) is null)
            {
                IsOpen = false;
            }

            Quiet();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Quiet();
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        await CopyAsync();
    }

    private void Say(string text)
    {
        _saying?.Dispose();
        CopyText = text;
        _saying = DispatcherTimer.RunOnce(Quiet, _said);
    }

    private void Quiet()
    {
        _saying?.Dispose();
        _saying = null;
        CopyText = Strings.Notice_CopyReport;
    }
}
