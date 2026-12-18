using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Shell;

public sealed class WindowHost(Func<Window> create, Func<bool> keepsRunning, Action entered, Action leaving, Action quit)
{
    private Window? _window;
    private Placement? _last;

    public bool IsOpen => _window is not null;

    public void Show()
    {
        if (_window is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        if (_last is not null)
        {
            leaving();
        }

        var window = create();
        if (_last is { } last)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = last.Position;
            window.Width = last.Size.Width;
            window.Height = last.Size.Height;
            window.WindowState = last.State;
        }

        var ending = false;
        window.Closing += (_, e) =>
        {
            ending = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
            _last = new Placement(window.Position, window.ClientSize, window.WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal);
        };
        window.Closed += (_, _) =>
        {
            _window = null;
            if (ending)
            {
                return;
            }

            if (keepsRunning())
            {
                entered();
            }
            else
            {
                quit();
            }
        };
        _window = window;
        window.Show();
        window.Activate();
    }

    private sealed record Placement(PixelPoint Position, Size Size, WindowState State);
}
