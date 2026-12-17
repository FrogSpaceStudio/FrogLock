using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace FrogLock.Desktop.Controls;

internal static class FilterTray
{
    public static void Attach(ToggleButton toggle, Control tray, ListBox first, params ListBox[] others)
    {
        tray.IsVisible = false;
        toggle.IsChecked = false;
        toggle.Click += (_, _) =>
        {
            tray.IsVisible = !tray.IsVisible;
            toggle.IsChecked = tray.IsVisible;
            if (tray.IsVisible)
            {
                Dispatcher.UIThread.Post(() => first.ContainerFromIndex(Math.Max(0, first.SelectedIndex))?.Focus(NavigationMethod.Tab),
                    DispatcherPriority.Loaded);
            }
        };

        foreach (var options in others.Prepend(first))
        {
            options.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    tray.IsVisible = false;
                    toggle.IsChecked = false;
                    toggle.Focus(NavigationMethod.Tab);
                    e.Handled = true;
                }
            }, RoutingStrategies.Tunnel);
        }
    }
}
