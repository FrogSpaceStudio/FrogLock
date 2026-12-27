namespace FrogLock.Core.Common;

public sealed record Capability(string Key, CapabilityState State, CapabilityReason Reason, string Evidence, DateTimeOffset CheckedAt)
{
    public CapabilityWarnings Warnings { get; init; }

    public string Detail { get; init; } = "";

    public Failure? Cause { get; init; }

    public bool IsAvailable => State == CapabilityState.Available;
}

public enum CapabilityState
{
    Available,

    ReadOnly,

    Unsupported,

    PendingValidation,

    TemporarilyBlocked,
}

public enum CapabilityReason
{
    None,

    NoInstallation,

    FolderNotFullPath,

    DeadlockNotFound,

    GameInfoNotRegularFile,

    GameInfoUnreadable,

    OutsideSteamLibrary,

    RealInstallationPending,

    SteamLibrariesUnknown,

    ConfigPending,

    WriteCheckFailed,

    FolderReadOnly,

    LimitedDurability,

    LimitedDurabilityNetworkDrive,

    GameInfoUnrecognized,

    GameRunning,

    SteamUpdating,

    IsolationUnchecked,

    IsolationFailed,
}

[Flags]
public enum CapabilityWarnings
{
    None = 0,

    UnverifiedShape = 1,

    GameStateUnknown = 2,
}
