using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace FrogLock.Setup.Wizard;

internal sealed partial class SetupApp : Application
{
    public SetupViewModel? Model { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Model is not null)
        {
            desktop.MainWindow = new SetupWindow { DataContext = Model };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
