namespace FrogLock.Core.Installations;

public sealed class DetectInstallations(ISteamLocator locator)
{
    public InstallationScan Execute()
    {
        var scan = locator.Scan();
        return scan with { Installations = scan.Installations.DistinctBy(installation => installation.PhysicalId).ToList() };
    }
}
