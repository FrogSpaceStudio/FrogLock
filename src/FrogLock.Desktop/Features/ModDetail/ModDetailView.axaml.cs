using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Features.ModPage;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.ModDetail;

public sealed partial class ModDetailView : UserControl
{
    private ModDetailViewModel? _followed;

    private InputElement? _held;

    private double? _start;

    private IDisposable[] _listening = [];

    public ModDetailView()
    {
        InitializeComponent();
        Identity.CreditsShown += (_, _) => PageTabs.ShowContent();
        PageScroll.ScrollChanged += OnPageMoved;
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree())
            {
                Follow(DataContext as ModDetailViewModel);
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _listening = TopLevel.GetTopLevel(this) is { } window
            ? [window.AddDisposableHandler(GotFocusEvent, OnFocusMoved, handledEventsToo: true),
                new HeldKey(window, source => source is Visual visual && this.IsVisualAncestorOf(visual))]
            : [];
        Follow(DataContext as ModDetailViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var listener in _listening)
        {
            listener.Dispose();
        }

        Follow(null);
    }

    private void Follow(ModDetailViewModel? detail)
    {
        if (_followed is not null)
        {
            _followed.PropertyChanged -= OnDetailChanged;
            _followed.ModPage.PropertyChanged -= OnDetailChanged;
        }

        _followed = detail;
        _held = null;
        if (_followed is not null)
        {
            _followed.PropertyChanged += OnDetailChanged;
            _followed.ModPage.PropertyChanged += OnDetailChanged;
            GoToFiles();
        }
    }

    private void OnDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModDetailViewModel.FilesRequested) or nameof(ModPageViewModel.Phase))
        {
            GoToFiles();
        }
        else if (e.PropertyName == nameof(ModDetailViewModel.IsDownloading))
        {
            Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded);
        }
    }

    private void RecoverFocus()
    {
        if (_held is not { } held || _followed is not { DownloadCommand.IsRunning: false, CancelDownloadCommand.IsRunning: false }
            || TopLevel.GetTopLevel(this) is not { FocusManager: { } focus } window || focus.GetFocusedElement() is not null)
        {
            return;
        }

        if (window.Classes.Contains(FocusRing.Keyboard) && PageScroll.Offset.Y == _start)
        {
            Return();
        }
        else
        {
            FocusOrder.InPlace(PageScroll, Return);
        }

        void Return()
        {
            if (!held.Focus(NavigationMethod.Tab) && Actions.FirstOrDefault(action => action.IsEffectivelyVisible) is { } shown && !FocusOrder.FocusFirst(shown))
            {
                FocusOrder.FocusNear(shown);
            }
        }
    }

    private void OnFocusMoved(object? sender, FocusChangedEventArgs e)
    {
        var focused = IsInAction(e.Source) ? e.Source as InputElement : null;
        if (focused != _held && PageScroll.BringIntoViewOnFocusChange)
        {
            _start = PageScroll.Offset.Y;
        }

        _held = focused;
    }

    private void OnPageMoved(object? sender, ScrollChangedEventArgs e)
    {
        var now = PageScroll.Offset.Y;
        var bySize = e.ExtentDelta != default || e.ViewportDelta != default;
        _start = _start is { } start && (bySize || start == now) ? now : null;
    }

    private bool IsInAction(object? source) => source is Visual visual && Actions.Any(action => action.IsVisualAncestorOf(visual));

    private Control[] Actions => [OwnedAction, MainAction, ActionFoot];

    private void GoToFiles()
    {
        if (_followed is { FilesRequested: true, ModPage.IsReady: true } detail)
        {
            detail.FilesRequested = false;
            PageTabs.GoToFiles();
        }
    }

    private void OnSeeChangelog(object? sender, RoutedEventArgs e) => PageTabs.ShowContent();
}
