using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class CommunityConfigView : UserControl
{
    private const int Passes = 3;

    public CommunityConfigView()
    {
        InitializeComponent();
        AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e is { NavigationMethod: NavigationMethod.Tab or NavigationMethod.Directional, Source: Control focused })
            {
                KeepInView(focused, Passes);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        LongTable.ReachEveryRow(Changes);
        ResetButton.LostFocus += (_, _) =>
        {
            if (!ResetButton.IsVisible)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
                    {
                        FocusOrder.FocusFirst(Changes);
                    }
                }, DispatcherPriority.Loaded);
            }
        };
    }

    private static void KeepInView(Control focused, int passes) => Dispatcher.UIThread.Post(() =>
    {
        if (focused.IsFocused && passes > 0)
        {
            focused.BringIntoView();
            KeepInView(focused, passes - 1);
        }
    }, DispatcherPriority.Loaded);
}
