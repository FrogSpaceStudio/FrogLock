using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class SettingItemView : UserControl
{
    public SettingItemView() => InitializeComponent();

    public void FocusControl()
    {
        var stops = this.GetVisualDescendants().OfType<WrapPanel>().First(panel => panel.Classes.Contains("controls"))
            .GetVisualDescendants().OfType<InputElement>()
            .Where(stop => stop.Focusable && stop.IsTabStop && stop.IsEffectivelyEnabled && stop.IsEffectivelyVisible);
        var control = stops.OrderBy(stop => stop.Classes.Contains("more")).ThenBy(stop => stop is ListBoxItem { IsSelected: false }).FirstOrDefault();
        (control ?? Frame).Focus(NavigationMethod.Tab);
    }
}
