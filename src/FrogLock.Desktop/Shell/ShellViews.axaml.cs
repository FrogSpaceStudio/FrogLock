using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Shell;

public sealed partial class Sidebar : UserControl
{
    public Sidebar()
    {
        InitializeComponent();
        Rail.Tapped += (_, e) => Return(e.Source as Avalonia.Visual);
        Rail.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None)
            {
                Return(e.Source as Avalonia.Visual);
            }
        };
    }

    private void Return(Avalonia.Visual? source)
    {
        if (source?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { IsSelected: true } && DataContext is ShellViewModel shell)
        {
            shell.ReturnToDestination();
        }
    }
}
