using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class UpdateReviewView : UserControl
{
    public UpdateReviewView()
    {
        InitializeComponent();
        OfferedList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && DataContext is UpdateReviewViewModel review)
        {
            review.ToggleSelectedCommand.Execute(null);
            e.Handled = true;
        }
    }
}
