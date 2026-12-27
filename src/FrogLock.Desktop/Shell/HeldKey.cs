using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FrogLock.Desktop.Shell;

internal sealed class HeldKey : IDisposable
{
    private readonly TopLevel _window;
    private readonly Func<object?, bool> _covers;

    private Key? _down;

    public HeldKey(TopLevel window, Func<object?, bool> covers)
    {
        (_window, _covers) = (window, covers);
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        if (window is Window owner)
        {
            owner.Deactivated += OnLeft;
        }
    }

    public void Dispose()
    {
        _window.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        _window.RemoveHandler(InputElement.KeyUpEvent, OnKeyUp);
        if (_window is Window owner)
        {
            owner.Deactivated -= OnLeft;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = e.Key == _down && (e.Source == sender || _covers(e.Source));
            _down = e.Key;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e) => _down = e.Key == _down ? null : _down;

    private void OnLeft(object? sender, EventArgs e) => _down = null;
}
