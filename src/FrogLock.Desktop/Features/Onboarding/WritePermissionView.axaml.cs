using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class WritePermissionView : UserControl
{
    private WritePermissionViewModel? _ask;

    public WritePermissionView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _ask?.PropertyChanged -= OnAskChanged;
            _ask = DataContext as WritePermissionViewModel;
            _ask?.PropertyChanged += OnAskChanged;
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => NotNowButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);
    }

    private void OnAskChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WritePermissionViewModel.Failure) && _ask is { Failure: not null })
        {
            Dispatcher.UIThread.Post(() => AllowButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);
        }
    }
}
