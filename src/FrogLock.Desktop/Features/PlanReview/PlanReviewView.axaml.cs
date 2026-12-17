using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed partial class PlanReviewView : UserControl
{
    public PlanReviewView() => InitializeComponent();

    private void OnInstallationDetailsClick(object? sender, RoutedEventArgs e)
    {
        if (InstallationToggle.IsChecked == true)
        {
            ContentScroll.Offset = default(Vector);
        }
    }
}
