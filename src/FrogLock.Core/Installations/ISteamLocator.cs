namespace FrogLock.Core.Installations;

public interface ISteamLocator
{
    InstallationScan Scan();

    SteamAppState ReadAppState(GameInstallation installation);

    IReadOnlyList<uint> AccountsThatPlayedDeadlock() => [];
}

public sealed record InstallationScan(IReadOnlyList<GameInstallation> Installations, IReadOnlyList<ScanDiagnostic> Diagnostics);

public sealed record ScanDiagnostic(string Path, string Reason);

public enum SteamAppState
{
    Idle,

    Updating,

    Unknown,
}
