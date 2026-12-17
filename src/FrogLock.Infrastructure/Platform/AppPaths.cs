using FrogLock.Core.Settings;
using FrogLock.Infrastructure.Settings;

namespace FrogLock.Infrastructure.Platform;

internal sealed record AppPaths(string Root)
{
    public string Logs => Path.Combine(Root, "logs");

    public string Bootstrap { get; init; } = Path.Combine(Root, BootstrapFile.Name);

    public static AppPaths ForCurrentUser()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(local)
            ? throw new InvalidOperationException("El SO no da una carpeta local de datos de aplicación para este usuario.")
            : StartingAt(Path.Combine(local, "FrogLock"));
    }

    public static AppPaths StartingAt(string start)
    {
        var bootstrap = Path.Combine(start, BootstrapFile.Name);
        var dataRoot = SettingsRegistry.DataRoot.Parse(BootstrapFile.Read(bootstrap).Settings.GetValueOrDefault(SettingsRegistry.DataRoot.Key));
        return new AppPaths(dataRoot.Length == 0 ? start : Path.GetFullPath(dataRoot)) { Bootstrap = bootstrap };
    }
}
