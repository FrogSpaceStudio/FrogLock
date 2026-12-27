using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Shell;

public sealed partial class Sidebar : UserControl
{
    private ListBoxItem? _pressed;

    public Sidebar()
    {
        InitializeComponent();
        Rail.AddHandler(PointerPressedEvent, (_, e) => _pressed = ChosenAt(e.Source), RoutingStrategies.Tunnel);
        Rail.Tapped += (_, e) => ReturnIfPressed(e.Source);
        Rail.DoubleTapped += (_, e) => ReturnIfPressed(e.Source);
        Rail.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None && ChosenAt(e.Source) is not null)
            {
                (DataContext as ShellViewModel)?.ReturnToStart();
                e.Handled = true;
            }
            else if (e.Key is Key.Up or Key.Down && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = Step(e.Source as Avalonia.Visual, e.Key == Key.Down ? 1 : -1);
            }
        }, RoutingStrategies.Tunnel);
        foreach (var destination in Rail.Items.OfType<ListBoxItem>())
        {
            destination.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty && !destination.IsVisible && KeyboardNavigation.GetTabOnceActiveElement(Rail) == destination)
                {
                    KeyboardNavigation.SetTabOnceActiveElement(Rail, null);
                }
            };
        }
    }

    private bool Step(Avalonia.Visual? source, int step)
    {
        var destinations = Rail.Items.OfType<ListBoxItem>().ToList();
        var at = source?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } focused ? destinations.IndexOf(focused) : -1;
        if (at < 0)
        {
            return false;
        }

        for (at += step; at >= 0 && at < destinations.Count; at += step)
        {
            if (destinations[at] is { IsEffectivelyEnabled: true, IsEffectivelyVisible: true } next)
            {
                return next.Focus(NavigationMethod.Directional);
            }
        }

        return false;
    }

    private static ListBoxItem? ChosenAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { IsSelected: true } item ? item : null;

    private void ReturnIfPressed(object? source)
    {
        if (_pressed is { } pressed && pressed == ChosenAt(source))
        {
            (DataContext as ShellViewModel)?.ReturnToStart();
        }
    }
}
