using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public sealed partial class ShellWindow : Window
{
    private const string SidebarOpen = "sidebar-open";

    private ShellViewModel? _shell;

    public ShellWindow()
    {
        InitializeComponent();
        FocusRing.FollowInput(this);
        Activated += (_, _) => _shell?.ReadAgain();
        MenuButton.Click += (_, _) => ToggleSidebar();
        Overlay.Closed += (_, _) => _shell?.Overlays.Close();
        AddHandler(PointerPressedEvent, OnSideButtonPressed, RoutingStrategies.Tunnel);
        NarrowStrip.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && NarrowStrip.IsVisible)
            {
                foreach (var layoutable in NarrowStrip.GetSelfAndVisualDescendants().OfType<Layoutable>())
                {
                    layoutable.InvalidateMeasure();
                }
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_shell is not null)
            {
                _shell.Overlays.PropertyChanged -= OnOverlaysChanged;
                _shell.Navigator.PropertyChanged -= OnNavigated;
                _shell.Navigator.ReturnedToStart -= OnReturnedToStart;
            }

            _shell = DataContext as ShellViewModel;
            if (_shell is not null)
            {
                _shell.Overlays.PropertyChanged += OnOverlaysChanged;
                _shell.Navigator.PropertyChanged += OnNavigated;
                _shell.Navigator.ReturnedToStart += OnReturnedToStart;
                ShowOverlay();
            }
        };
    }

    public OverlayHost OverlayLayer => Overlay;

    public bool IsSidebarOpen => Classes.Contains(SidebarOpen);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty)
        {
            var mode = WindowLayout.ModeOf(ClientSize.Width);
            if (mode != WindowLayout.GetMode(this))
            {
                Classes.Set(SidebarOpen, false);
            }

            WindowLayout.SetMode(this, mode);
            WindowLayout.SetIsShort(this, ClientSize.Height < WindowLayout.ShortBelow);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsSidebarOpen && !Overlay.IsOpen)
        {
            CloseSidebar(returnFocus: true);
            e.Handled = true;
        }
        else if (e.Key == Key.F6 && !Overlay.IsOpen && !IsSidebarOpen)
        {
            Control[] regions = [SidebarRegion, ContentRegion];
            var focused = FocusManager?.GetFocusedElement() as Control;
            var current = Array.FindIndex(regions, region => focused is not null && (region == focused || region.IsVisualAncestorOf(focused)));
            var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? regions.Length - 1 : 1;
            for (var i = 1; i <= regions.Length; i++)
            {
                if (FocusOrder.FocusFirst(regions[(((current + (step * i)) % regions.Length) + regions.Length) % regions.Length]))
                {
                    break;
                }
            }

            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control && !Overlay.IsOpen
            && ContentRegion.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(box => box.Name == "SearchBox" && box.IsEffectivelyVisible && box.IsEffectivelyEnabled) is { } search)
        {
            CloseSidebar(returnFocus: false);
            search.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void ToggleSidebar()
    {
        if (IsSidebarOpen)
        {
            CloseSidebar(returnFocus: true);
            return;
        }

        Classes.Set(SidebarOpen, true);
        Dispatcher.UIThread.Post(() => FocusOrder.FocusFirst(SidebarRegion), DispatcherPriority.Loaded);
    }

    private void OnSidebarVeilPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseSidebar(returnFocus: true);
        e.Handled = true;
    }

    private void OnSideButtonPressed(object? sender, PointerPressedEventArgs e)
    {
        var command = e.GetCurrentPoint(this).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.XButton1Pressed => _shell?.GoBackCommand,
            PointerUpdateKind.XButton2Pressed => _shell?.GoForwardCommand,
            _ => null,
        };
        if (command is null)
        {
            return;
        }

        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        e.Handled = true;
    }

    private void OnReturnedToStart()
    {
        CloseSidebar(returnFocus: false);
        foreach (var scroll in Screen.GetVisualDescendants().OfType<ScrollViewer>())
        {
            scroll.Offset = default;
        }
    }

    private void OnNavigated(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigator.CurrentRoute) && IsSidebarOpen)
        {
            CloseSidebar(returnFocus: false);
        }
    }

    private void CloseSidebar(bool returnFocus)
    {
        if (!IsSidebarOpen)
        {
            return;
        }

        Classes.Set(SidebarOpen, false);
        if (returnFocus && !MenuButton.Focus(NavigationMethod.Tab))
        {
            Dispatcher.UIThread.Post(() => MenuButton.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
        }
    }

    private void OnOverlaysChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowOverlay();

    private void ShowOverlay()
    {
        if (_shell?.Overlays.Current is { } current && !Overlay.IsOpen)
        {
            CloseSidebar(returnFocus: true);
            Overlay.Open(current);
        }
        else if (_shell?.Overlays.Current is null && Overlay.IsOpen)
        {
            Overlay.Close();
        }
    }
}
