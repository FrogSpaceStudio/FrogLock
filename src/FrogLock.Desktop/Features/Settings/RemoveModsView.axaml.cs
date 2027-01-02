using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class RemoveModsView : UserControl
{
    public RemoveModsView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => CancelButton.Focus(NavigationMethod.Tab), DispatcherPriority.Input);
    }
}
