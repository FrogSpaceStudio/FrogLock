using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop;

public sealed class App : Application
{
    private readonly Action<IClassicDesktopStyleApplicationLifetime>? _started;
    private readonly Func<Appearance> _appearance = () => Appearance.Default;

    public App()
    {
    }

    internal App(Action<IClassicDesktopStyleApplicationLifetime> started, Func<Appearance> appearance)
    {
        _started = started;
        _appearance = appearance;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Appearance.Follow(this, _appearance);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _started?.Invoke(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
