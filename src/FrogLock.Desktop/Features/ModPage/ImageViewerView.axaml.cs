using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class ImageViewerView : UserControl
{
    public ImageViewerView() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || DataContext is not ImageViewerViewModel { Page: var page })
        {
            return;
        }

        ICommand? turn = e.Key switch
        {
            Key.Left => page.PreviousImageCommand,
            Key.Right => page.NextImageCommand,
            _ => null,
        };
        if (turn is null)
        {
            return;
        }

        if (turn.CanExecute(null))
        {
            turn.Execute(null);
        }

        e.Handled = true;
    }

    private void OnOutsidePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && DataContext is ImageViewerViewModel viewer)
        {
            e.Handled = true;
            viewer.CloseCommand.Execute(null);
        }
    }
}
