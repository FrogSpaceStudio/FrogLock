using Avalonia;
using FrogLock.Desktop.Composition;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(Strings.App_FrogLockF0OnlyRunsOn);
            return 1;
        }

        return Startup.Run(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
