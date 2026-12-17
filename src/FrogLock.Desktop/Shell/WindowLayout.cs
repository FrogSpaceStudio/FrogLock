using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Shell;

public enum LayoutMode
{
    Wide,

    Medium,

    Narrow,
}

public sealed class WindowLayout
{
    public const double WideFrom = 1100;

    public const double MediumFrom = 900;

    public const double RoomyFrom = 1280;

    public const double ShortBelow = 500;

    public static readonly AttachedProperty<LayoutMode> ModeProperty =
        AvaloniaProperty.RegisterAttached<WindowLayout, Control, LayoutMode>("Mode", inherits: true);

    public static readonly AttachedProperty<bool> IsShortProperty =
        AvaloniaProperty.RegisterAttached<WindowLayout, Control, bool>("IsShort", inherits: true);

    public static readonly AttachedProperty<bool> IsRoomyProperty =
        AvaloniaProperty.RegisterAttached<WindowLayout, Control, bool>("IsRoomy", inherits: true);

    private WindowLayout()
    {
    }

    public static LayoutMode ModeOf(double width) => width >= WideFrom ? LayoutMode.Wide : width >= MediumFrom ? LayoutMode.Medium : LayoutMode.Narrow;

    public static LayoutMode GetMode(Control control) => control.GetValue(ModeProperty);

    public static void SetMode(Control control, LayoutMode value) => control.SetValue(ModeProperty, value);

    public static bool GetIsShort(Control control) => control.GetValue(IsShortProperty);

    public static void SetIsShort(Control control, bool value) => control.SetValue(IsShortProperty, value);

    public static bool GetIsRoomy(Control control) => control.GetValue(IsRoomyProperty);

    public static void SetIsRoomy(Control control, bool value) => control.SetValue(IsRoomyProperty, value);
}
