using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public static class CapabilityTexts
{
    public static string Reason(Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (capability.Reason == CapabilityReason.None)
        {
            return string.Join(' ', Enum.GetValues<CapabilityWarnings>()
                .Where(warning => warning != CapabilityWarnings.None && capability.Warnings.HasFlag(warning))
                .Select(Warning));
        }

        return capability.Key == InstallationCapabilities.LaunchKey && LaunchReason(capability.Reason) is { } launch ? launch
            : capability.Key == InstallationCapabilities.ConfigKey && ConfigReason(capability.Reason) is { } config ? config
            : Reason(capability.Reason, capability.Detail, capability.Cause);
    }

    public static string Reason(CapabilityReason reason, string detail, Failure? cause = null) => reason switch
    {
        CapabilityReason.None => "",
        CapabilityReason.NoInstallation => Strings.Capability_NoInstallation,
        CapabilityReason.FolderNotFullPath => Strings.Capability_FolderNotFullPath,
        CapabilityReason.DeadlockNotFound => Localized.Format(Strings.Capability_DeadlockNotFound, detail),
        CapabilityReason.GameInfoNotRegularFile => Strings.Capability_GameInfoNotRegularFile,
        CapabilityReason.GameInfoUnreadable => Localized.Format(Strings.Capability_GameInfoUnreadable, Quoted(detail, cause)),
        CapabilityReason.OutsideSteamLibrary => Strings.Capability_OutsideSteamLibrary,
        CapabilityReason.RealInstallationPending => Strings.Capability_RealInstallationPending,
        CapabilityReason.SteamLibrariesUnknown => Strings.Capability_SteamLibrariesUnknown,
        CapabilityReason.ConfigPending => Strings.Capability_ConfigPending,
        CapabilityReason.WriteCheckFailed => Strings.Capability_WriteCheckFailed,
        CapabilityReason.FolderReadOnly => Strings.Capability_FolderReadOnly,
        CapabilityReason.LimitedDurability => Localized.Format(Strings.Capability_LimitedDurability, detail),
        CapabilityReason.LimitedDurabilityNetworkDrive => Localized.Format(Strings.Capability_LimitedDurabilityNetworkDrive, detail),
        CapabilityReason.GameInfoUnrecognized => Localized.Format(Strings.Capability_GameInfoUnrecognized, Quoted(detail, cause)),
        CapabilityReason.GameRunning => Strings.Capability_GameRunning,
        CapabilityReason.SteamUpdating => Strings.Capability_SteamUpdating,
        CapabilityReason.IsolationUnchecked => Strings.Capability_IsolationUnchecked,
        CapabilityReason.IsolationFailed => Strings.Capability_IsolationFailed,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    public static string Warning(CapabilityWarnings warning) => warning switch
    {
        CapabilityWarnings.UnverifiedShape => Strings.Capability_UnverifiedShape,
        CapabilityWarnings.GameStateUnknown => Strings.Capability_GameStateUnknown,
        _ => throw new ArgumentOutOfRangeException(nameof(warning), warning, null),
    };

    internal static string? ConfigReason(CapabilityReason reason) => reason switch
    {
        CapabilityReason.SteamLibrariesUnknown => Strings.Capability_ConfigSteamUnknown,
        CapabilityReason.FolderReadOnly => Strings.Capability_ConfigReadOnly,
        CapabilityReason.LimitedDurability or CapabilityReason.LimitedDurabilityNetworkDrive => Strings.Capability_ConfigLimitedDurability,
        _ => null,
    };

    private static string Quoted(string detail, Failure? cause) => cause is null ? detail : FailureTexts.Cause(cause);

    private static string? LaunchReason(CapabilityReason reason) => reason switch
    {
        CapabilityReason.NoInstallation => Strings.Capability_LaunchNoInstallation,
        CapabilityReason.GameRunning => Strings.Capability_LaunchGameRunning,
        CapabilityReason.SteamUpdating => Strings.Capability_LaunchSteamUpdating,
        _ => null,
    };
}
