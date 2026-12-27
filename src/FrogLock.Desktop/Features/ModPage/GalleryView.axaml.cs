using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class GalleryView : UserControl
{
    public GalleryView()
    {
        InitializeComponent();
        GalleryStrip.LayoutUpdated += (_, _) =>
        {
            if (KeyboardNavigation.GetTabOnceActiveElement(GalleryStrip) is Visual active && !active.IsEffectivelyVisible)
            {
                KeyboardNavigation.SetTabOnceActiveElement(GalleryStrip, null);
            }
        };
    }
}
