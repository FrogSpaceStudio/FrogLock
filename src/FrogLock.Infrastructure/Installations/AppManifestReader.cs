using System.Globalization;
using FrogLock.Core.Installations;

namespace FrogLock.Infrastructure.Installations;

internal static class AppManifestReader
{
    public static string PathIn(string library) =>
        Path.Combine(library, "steamapps", $"appmanifest_{GameInstallation.SteamAppId.ToString(CultureInfo.InvariantCulture)}.acf");

    public static AppManifest Read(string path) => Interpret(VdfReader.ReadFile(path));

    public static AppManifest Interpret(VdfObject document)
    {
        var state = document.Object("AppState") ?? throw Rejected("no tiene el bloque AppState");
        if (Number(state, "appid") != GameInstallation.SteamAppId)
        {
            throw Rejected($"no es el manifiesto de la aplicación {GameInstallation.SteamAppId}");
        }

        var installDir = state.Text("installdir");
        if (string.IsNullOrWhiteSpace(installDir) || installDir is "." or ".." || installDir.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw Rejected("installdir no es un nombre de carpeta");
        }

        return new AppManifest(installDir, Number(state, "buildid"), Number(state, "StateFlags"));
    }

    private static long Number(VdfObject state, string key) =>
        long.TryParse(state.Text(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Rejected($"{key} falta o no es un número");

    private static VdfException Rejected(string reason) => new(VdfProblem.Malformed, 0, reason);
}

internal sealed record AppManifest(string InstallDir, long BuildId, long StateFlags)
{
    private const long FullyInstalled = 4;
    private const long AppRunning = 64;

    public SteamAppState State => (StateFlags & ~AppRunning) == FullyInstalled ? SteamAppState.Idle : SteamAppState.Updating;
}
