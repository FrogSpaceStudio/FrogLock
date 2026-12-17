using System.Diagnostics;
using System.Globalization;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;

namespace FrogLock.Infrastructure.Launch;

internal sealed class SteamLauncher(Func<ProcessStartInfo, Process?> start) : IGameLauncher
{
    public static readonly string LaunchUri = string.Create(CultureInfo.InvariantCulture, $"steam://rungameid/{GameInstallation.SteamAppId}");

    public SteamLauncher()
        : this(Process.Start)
    {
    }

    public void Launch()
    {
        using var handler = start(new ProcessStartInfo(LaunchUri) { UseShellExecute = true });
    }
}
