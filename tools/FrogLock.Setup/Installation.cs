using Microsoft.Win32;

namespace FrogLock.Setup;

internal sealed record Installation(string Root, string Shortcut, string UninstallKey, string RunKey)
{
    public const string ProductUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FrogLock";

    public const string WindowsRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public const string RunValue = "FrogLock";

    public const string AppExecutable = "FrogLock.Desktop.exe";

    public const string SetupExecutable = "FrogLock.Setup.exe";

    public const string Publisher = "FrogSpace Studio";

    public static string DefaultRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FrogLock");

    public static string DataRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrogLock");

    public string Executable => Path.Combine(Root, AppExecutable);

    public string Setup => Path.Combine(Root, SetupExecutable);

    public static Installation ForCurrentUser(string root) => new(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FrogLock.lnk"),
        ProductUninstallKey, WindowsRunKey);

    public static string RecordedRoot()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ProductUninstallKey);
        return key?.GetValue("InstallLocation") as string ?? DefaultRoot;
    }

    public string? RecordedVersion()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key is not null && Is(key.GetValue("InstallLocation") as string) && Directory.Exists(Root) ? key.GetValue("DisplayVersion") as string : null;
    }

    public bool Is(string? folder) =>
        folder is not null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), Root, StringComparison.OrdinalIgnoreCase);

    public bool Contains(string path) =>
        Path.GetFullPath(path).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
