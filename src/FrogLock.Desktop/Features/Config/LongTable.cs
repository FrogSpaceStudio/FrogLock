using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Config;

internal static class LongTable
{
    public static void ReachEveryRow(ItemsControl table)
    {
        KeyboardNavigation.SetTabNavigation(table, KeyboardNavigationMode.Once);
        ForgetHidden(table);
        table.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e is { Key: Key.Tab, KeyModifiers: KeyModifiers.None or KeyModifiers.Shift, Source: InputElement focused }
                && focused.GetVisualAncestors().OfType<Control>().FirstOrDefault(ancestor => table.IndexFromContainer(ancestor) >= 0) is { } row)
            {
                e.Handled = Reach(table, row, focused, e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            }
        }, RoutingStrategies.Tunnel);
    }

    public static void ForgetHidden(Control list) => list.LayoutUpdated += (_, _) =>
    {
        if (KeyboardNavigation.GetTabOnceActiveElement(list) is Visual last && (TopLevel.GetTopLevel(last) is null || !last.IsEffectivelyVisible))
        {
            KeyboardNavigation.SetTabOnceActiveElement(list, null);
        }
    };

    private static bool Reach(ItemsControl table, Control row, InputElement focused, int step)
    {
        var stops = Stops(row);
        var next = stops.IndexOf(Stop(focused)) + step;
        if (next >= 0 && next < stops.Count)
        {
            return Focus(stops[next]);
        }

        for (var index = table.IndexFromContainer(row) + step; index >= 0 && index < table.ItemCount; index += step)
        {
            if (table.ContainerFromIndex(index) is null)
            {
                TopLevel.GetTopLevel(table)?.FocusManager?.Focus(null);
                table.ScrollIntoView(index);
                table.UpdateLayout();
            }

            if (table.ContainerFromIndex(index) is { } other && Stops(other) is { Count: > 0 } there)
            {
                return Focus(step > 0 ? there[0] : there[^1]);
            }
        }

        return false;
    }

    private static List<InputElement> Stops(Control row) =>
    [
        .. row.GetVisualDescendants().OfType<InputElement>()
            .Where(element => element is { Focusable: true, IsTabStop: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true }).Select(Stop).Distinct(),
    ];

    private static InputElement Stop(InputElement element) => element.FindAncestorOfType<ListBox>(includeSelf: true) ?? element;

    private static bool Focus(InputElement stop) =>
        ((stop as ListBox)?.ContainerFromIndex(Math.Max(((ListBox)stop).SelectedIndex, 0)) ?? stop).Focus(NavigationMethod.Tab);
}
