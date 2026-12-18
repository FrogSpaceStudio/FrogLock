using System.Runtime.Versioning;
using FrogLock.Core.Settings;
using Microsoft.Win32;

namespace FrogLock.Infrastructure.Platform;

[SupportedOSPlatform("windows")]
internal sealed class LoginStartupWindows(string executable, string root = LoginStartupWindows.CurrentVersion) : ILoginStartup
{
    public const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion";

    public const string ValueName = "FrogLock";

    public const string BackgroundArgument = "--background";

    private readonly string _run = root + @"\Run";
    private readonly string _approved = root + @"\Explorer\StartupApproved\Run";
    private readonly string _command = $"\"{executable}\" {BackgroundArgument}";

    public LoginStartupState Read()
    {
        using var run = Registry.CurrentUser.OpenSubKey(_run);
        if (run?.GetValue(ValueName) is not string command || !string.Equals(command, _command, StringComparison.OrdinalIgnoreCase))
        {
            return LoginStartupState.Off;
        }

        using var approved = Registry.CurrentUser.OpenSubKey(_approved);
        return approved?.GetValue(ValueName) is byte[] { Length: > 0 } decision && (decision[0] & 1) == 1
            ? LoginStartupState.BlockedBySystem
            : LoginStartupState.On;
    }

    public void Change(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(_run);
        if (enabled)
        {
            run.SetValue(ValueName, _command);
        }
        else
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
