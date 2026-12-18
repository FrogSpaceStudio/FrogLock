using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FrogLock.Desktop.Shell;

internal static class FocusRing
{
    public const string Keyboard = "keyboard-focus";

    private const string FocusVisible = ":focus-visible";

    public static void FollowInput(Window window)
    {
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (Navigates(e))
            {
                window.Classes.Set(Keyboard, true);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        window.AddHandler(InputElement.PointerPressedEvent, (_, _) =>
        {
            window.Classes.Set(Keyboard, false);
            Hide(window.FocusManager?.GetFocusedElement());
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        window.AddHandler(InputElement.GotFocusEvent, (_, e) =>
        {
            if (!window.Classes.Contains(Keyboard))
            {
                Hide(e.Source);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static bool Navigates(KeyEventArgs e) => e.Key switch
    {
        Key.Tab or Key.F6 => true,
        Key.Up or Key.Down or Key.Left or Key.Right => e.Source is not TextBox,
        _ => false,
    };

    private static void Hide(object? focused)
    {
        if (focused is Control control)
        {
            ((IPseudoClasses)control.Classes).Set(FocusVisible, false);
        }
    }
}
