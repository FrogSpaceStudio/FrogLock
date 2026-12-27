using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryPageView : UserControl
{
    private Control? _lost;

    private Control? _recovered;

    private double? _start;

    private Task? _awaited;

    private bool _reviewsFile;

    private IDisposable[] _listening = [];

    public LibraryPageView()
    {
        InitializeComponent();
        Identity.CreditsShown += (_, _) => PageTabs.ShowContent();
        AddHandler(KeyDownEvent, OnKeyDown);
        AddHandler(LostFocusEvent, OnFocusLost);
        PageView.ScrollChanged += OnPageMoved;
        LayoutUpdated += (_, _) => RecoverFocus();
    }

    public void Open()
    {
        _reviewsFile = false;
        PageView.Offset = default;
        BackButton.Focus(NavigationMethod.Tab);
    }

    public void GoToFiles() => PageFiles.GoToTiles();

    public void ShowReview()
    {
        _reviewsFile = true;
        ReviewNote.BringIntoView();
        ReviewText.Focus(NavigationMethod.Tab);
    }

    public void ReturnToRemove() => RemoveButton.Focus(NavigationMethod.Tab);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _listening = TopLevel.GetTopLevel(this) is { } window
            ? [new HeldKey(window, source => source is Visual visual && this.IsVisualAncestorOf(visual)),
                window.AddDisposableHandler(GotFocusEvent, OnFocusMoved, handledEventsToo: true)]
            : [];
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var listener in _listening)
        {
            listener.Dispose();
        }

        (_lost, _recovered) = (null, null);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is LibraryViewModel { IsPageOpen: true } library)
        {
            library.ClosePageCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnFocusLost(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Control control && !PageFiles.IsVisualAncestorOf(control) && !CanFocus(control))
        {
            (_lost, _start) = (control, PageView.Offset.Y);
            Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded);
        }
    }

    private void RecoverFocus()
    {
        if (_lost is not { } lost || !IsEffectivelyVisible || DataContext is not LibraryViewModel library
            || TopLevel.GetTopLevel(this) is not { FocusManager: { } focus } window || focus.GetFocusedElement() is not null || IsWaiting(lost, library))
        {
            return;
        }

        _lost = null;
        if (window.Classes.Contains(FocusRing.Keyboard) && _start is not null)
        {
            Return();
            (_recovered, _start) = (focus.GetFocusedElement() as Control, PageView.Offset.Y);
        }
        else
        {
            FocusOrder.InPlace(PageView, Return);
        }

        _reviewsFile &= library.ReviewedFile is not null;

        void Return()
        {
            var returned = _reviewsFile && library.ReviewedFile is null && ReviewNote.IsVisualAncestorOf(lost) && PageFiles.ReturnToTile();
            if (!returned && !(CanFocus(lost) && lost.Focus(NavigationMethod.Tab)))
            {
                FocusOrder.FocusNear(lost);
            }
        }
    }

    private void OnFocusMoved(object? sender, FocusChangedEventArgs e) => (_lost, _recovered) = (null, null);

    private void OnPageMoved(object? sender, ScrollChangedEventArgs e)
    {
        var now = PageView.Offset.Y;
        var bySize = e.ExtentDelta != default || e.ViewportDelta != default;
        _start = _start is { } start && (bySize || start == now) ? now : null;
        if (bySize && _start is not null && _recovered is { } recovered)
        {
            recovered.BringIntoView();
            _start = PageView.Offset.Y;
        }
    }

    private bool IsWaiting(Control lost, LibraryViewModel library)
    {
        if (lost is Button { IsEffectivelyVisible: true, Command: IAsyncRelayCommand { ExecutionTask: { IsCompleted: false } running } })
        {
            if (_awaited != running)
            {
                _awaited = running;
                running.ContinueWith(_ => Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded), TaskScheduler.Default);
            }

            return true;
        }

        return PageTabs.IsVisualAncestorOf(lost) && library.ModPage.IsLoading;
    }

    private static bool CanFocus(Control control) => control is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };
}
