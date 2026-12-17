using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public interface IGameFolderProbe
{
    GameFolder Probe(string folder);
}

public abstract record GameFolder;

public sealed record GameFolderFound(GameInstallation Installation, string ManagedRoot, GameInfoShape GameInfo, string Detail, SteamListing Listing) : GameFolder
{
    public Failure? Rejection { get; init; }
}

public sealed record GameFolderRejected(string Folder, CapabilityReason Reason, string Detail = "") : GameFolder
{
    public Failure? Cause { get; init; }
}

public enum GameInfoShape
{
    Verified,

    Unverified,

    Unrecognized,
}

public enum SteamListing
{
    Unlisted,

    Listed,

    Unknown,
}
