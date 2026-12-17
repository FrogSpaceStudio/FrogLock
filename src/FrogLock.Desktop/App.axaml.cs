using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop;

public sealed class App : Application
{
    private readonly Func<Window>? _createMainWindow;
    private readonly Func<Appearance> _appearance = () => Appearance.Default;

    public App()
    {
    }

    internal App(Func<Window> createMainWindow, Func<Appearance> appearance)
    {
        _createMainWindow = createMainWindow;
        _appearance = appearance;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Appearance.Follow(this, _appearance);
        if (_createMainWindow is not null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _createMainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
