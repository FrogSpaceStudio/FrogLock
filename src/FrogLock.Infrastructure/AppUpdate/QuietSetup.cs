using System.Diagnostics;
using System.Globalization;
using FrogLock.Core.AppUpdate;

namespace FrogLock.Infrastructure.AppUpdate;

internal sealed class QuietSetup : IAppInstaller
{
    public void Launch(DownloadedSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var start = new ProcessStartInfo(setup.Path)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(setup.Path)!,
        };
        start.ArgumentList.Add("--quiet");
        start.ArgumentList.Add("--after");
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--launch");
        using var installer = Process.Start(start)
            ?? throw new InvalidOperationException($"No se pudo iniciar {setup.Path}. FrogLock sigue como estaba.");
    }
}
