using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public sealed partial class Overlays(Func<Route, ScreenViewModel> create) : ObservableObject
{
    [ObservableProperty]
    public partial ScreenViewModel? Current { get; private set; }

    public void Open(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (Current is not null)
        {
            return;
        }

        var screen = create(route);
        Current = screen;
        screen.Activate();
    }

    public async Task<ScreenViewModel> OpenWhenFreeAsync(Route route, CancellationToken cancellationToken)
    {
        while (true)
        {
            var free = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var opened = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (Current is null)
                {
                    Open(route);
                    return Current;
                }

                void OnClosed(object? sender, PropertyChangedEventArgs e)
                {
                    if (Current is null)
                    {
                        PropertyChanged -= OnClosed;
                        free.TrySetResult();
                    }
                }

                PropertyChanged += OnClosed;
                return null;
            });
            if (opened is not null)
            {
                return opened;
            }

            await free.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void Close()
    {
        if (Current is not { } screen)
        {
            return;
        }

        Current = null;
        screen.Deactivate();
    }
}
