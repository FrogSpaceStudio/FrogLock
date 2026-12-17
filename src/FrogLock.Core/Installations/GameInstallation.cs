namespace FrogLock.Core.Installations;

public sealed record GameInstallation(string Root, SteamKind Client, string Library, long BuildId, string PhysicalId)
{
    public const int SteamAppId = 1422450;
}

public enum SteamKind
{
    Native,
}
