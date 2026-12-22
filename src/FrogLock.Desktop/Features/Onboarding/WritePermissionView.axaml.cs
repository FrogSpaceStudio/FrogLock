using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class WritePermissionView : UserControl
{
    public WritePermissionView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => NotNowButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);
    }
}
