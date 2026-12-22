using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Stats;

public sealed partial class StatsView : UserControl
{
    private StatsViewModel? _screen;

    public StatsView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        QueryBox.AddHandler(KeyDownEvent, OnQueryKeyDown, RoutingStrategies.Tunnel);
        ResultList.AddHandler(KeyDownEvent, OnResultKeyDown, RoutingStrategies.Tunnel);
        Results.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                CloseTray();
                e.Handled = true;
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_screen is not null)
            {
                _screen.PropertyChanged -= OnScreenChanged;
            }

            _screen = DataContext as StatsViewModel;
            if (_screen is not null)
            {
                _screen.PropertyChanged += OnScreenChanged;
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control && QueryBox.IsEffectivelyVisible)
            {
                e.Handled = QueryBox.Focus(NavigationMethod.Tab);
                QueryBox.SelectAll();
            }
        };
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatsViewModel.Shown))
        {
            PageScroll.Offset = default;
        }
        else if (e.PropertyName == nameof(StatsViewModel.IsSearching) && _screen is { IsSearching: false }
            && TopLevel.GetTopLevel(this) is { } window && window.FocusManager?.GetFocusedElement() is null)
        {
            QueryBox.Focus(NavigationMethod.Directional);
        }
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = FocusResult(0);
        }
    }

    private void OnResultKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)
            || e.Source is not Button { DataContext: PlayerChoice choice } || _screen is not { } screen)
        {
            return;
        }

        var index = screen.QueryResults.IndexOf(choice) + (e.Key == Key.Down ? 1 : -1);
        if (index < 0)
        {
            QueryBox.Focus(NavigationMethod.Directional);
        }
        else
        {
            FocusResult(index);
        }

        e.Handled = true;
    }

    private bool FocusResult(int index) =>
        ResultList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<Button>().FirstOrDefault()?.Focus(NavigationMethod.Directional) ?? false;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_screen is { ShowsSearchTray: true } && e.Source is Visual pressed && !Results.IsVisualAncestorOf(pressed)
            && !ReferenceEquals(pressed, Results) && !QueryBox.IsVisualAncestorOf(pressed))
        {
            CloseTray();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => CloseTray();

    private void CloseTray()
    {
        if (Results.IsKeyboardFocusWithin)
        {
            QueryBox.Focus(NavigationMethod.Directional);
        }

        _screen?.CloseSearchCommand.Execute(null);
    }
}
