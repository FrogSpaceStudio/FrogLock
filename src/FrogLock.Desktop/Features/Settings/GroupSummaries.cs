using FrogLock.Core.AppUpdate;
using FrogLock.Core.Common;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

internal static class GroupSummaries
{
    public static string General(ChoiceSettingItem language, ChoiceSettingItem keepInBackground) => Localized.Format(
        keepInBackground.IsOn ? Strings.Settings_SummaryBackground : Strings.Settings_SummaryQuits, language.Selected?.Text);

    public static string Look(ChoiceSettingItem theme, ChoiceSettingItem textSize) =>
        Localized.Format(Strings.Settings_SummaryLook, theme.Selected?.Text, textSize.Selected?.Text);

    public static (string Summary, bool NeedsAttention) Game(InstallationState installations) => installations switch
    {
        { IsLoaded: false } => (Strings.Shell_LookingForInstallation, false),
        { Selected: null } => (Strings.Common_NoInstallation, true),
        { Capabilities.Apply: { IsAvailable: false } apply } when IsFault(apply.Reason) => (Strings.Common_CannotApply, true),
        { Writes: null } => (Strings.Settings_SummaryWithoutPermission, false),
        _ => (Strings.Settings_SummaryWithPermission, false),
    };

    private static bool IsFault(CapabilityReason reason) => reason is not (CapabilityReason.None
        or CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown or CapabilityReason.ConfigPending
        or CapabilityReason.GameRunning or CapabilityReason.SteamUpdating
        or CapabilityReason.IsolationUnchecked or CapabilityReason.IsolationFailed);

    public static (string Summary, bool NeedsAttention) Privacy(IReadOnlyCollection<ConsentSettingItem> flows, IsolationState? isolation)
    {
        var unavailable = isolation is null or { IsChecking: false, IsUnavailable: true };
        return (Localized.Format(unavailable ? Strings.Settings_SummaryIsolation : Strings.Settings_SummaryConnections,
            Formats.Count(flows.Count(flow => flow.IsAllowed)), Formats.Count(flows.Count)), unavailable);
    }

    public static string Storage(long? mods) =>
        mods is { } bytes ? Localized.Format(Strings.Settings_SummaryStorage, Formats.Size(bytes)) : Strings.Settings_Measuring;

    public static (string Summary, bool NeedsAttention) App(SettingItem row, string version) => row switch
    {
        AppUpdateSettingItem { Available: { } available } => (Localized.Format(Strings.AppUpdate_Available, available.Version.Text), true),
        AppUpdateSettingItem { ShowsViewInPrivacy: false, State.Last.Status: AppUpdateStatus.UpToDate } =>
            (Localized.Format(Strings.Settings_SummaryUpToDate, version), false),
        AppUpdateSettingItem => (Localized.Format(Strings.Settings_SummaryNotChecked, version), false),
        _ => (version, false),
    };
}
