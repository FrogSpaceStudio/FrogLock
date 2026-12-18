using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public static class SettingItems
{
    public static string ReadOnlyNextStep => Strings.Settings_YouCanStillUseIt;

    public static ChoiceSettingItem Theme(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Theme, settings, update, SettingsSection.Appearance, Strings.Settings_Theme,
        Strings.Settings_AppliesRightAwayWhenSystem,
        Strings.Settings_AppearanceDarkLightModeColor,
        [(ThemePreference.System, new(Strings.Settings_System)), (ThemePreference.Dark, new(Strings.Settings_Dark)), (ThemePreference.Light, new(Strings.Settings_Light))],
        _ => ApplyAppearance(settings), tiled: true);

    public static ChoiceSettingItem TextSize(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.TextSize, settings, update, SettingsSection.Appearance, Strings.Settings_TextSize,
        Strings.Settings_TextSizeScalesAllText, Strings.Settings_TextSizeKeywords,
        [.. Enum.GetValues<Core.Settings.TextSize>().Select(size => (size, new ChoiceOption(Formats.Percent(Desktop.Theme.Appearance.Scale(size)))))],
        _ => ApplyAppearance(settings));

    public static ChoiceSettingItem Contrast(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Contrast, settings, update, SettingsSection.Accessibility, Strings.Settings_HighContrast,
        Strings.Settings_HighContrastStrongerBorders, Strings.Settings_HighContrastKeywords,
        [(ContrastPreference.System, new(Strings.Settings_SameAsSystem)), (ContrastPreference.High, new(Strings.Settings_On))],
        _ => ApplyAppearance(settings));

    public static ChoiceSettingItem Motion(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Motion, settings, update, SettingsSection.Accessibility, Strings.Settings_ReduceMotion,
        Strings.Settings_ReduceMotionRemovesAnimations, Strings.Settings_ReduceMotionKeywords,
        [(MotionPreference.Full, new(Strings.Settings_Off)), (MotionPreference.Reduced, new(Strings.Settings_On))],
        _ => ApplyAppearance(settings));

    public static ChoiceSettingItem KeepInBackground(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Closing, settings, update, SettingsSection.Startup, Strings.Settings_KeepInBackground,
        Strings.Settings_KeepInBackgroundConsequence, Strings.Settings_KeepInBackgroundKeywords,
        [(CloseBehavior.Quit, new(Strings.Settings_Off)), (CloseBehavior.KeepInBackground, new(Strings.Settings_On))]);

    public static ChoiceSettingItem OpenWithWindows(ILoginStartup startup) => ChoiceSettingItem.Switch(
        SettingsSection.Startup, Strings.Settings_OpenWithWindows, Strings.Settings_OpenWithWindowsConsequence, Strings.Settings_OpenWithWindowsKeywords,
        () => startup.Read() == LoginStartupState.On, startup.Change,
        () => startup.Read() == LoginStartupState.BlockedBySystem ? Strings.Settings_OpenWithWindowsBlocked : null);

    public static ChoiceSettingItem AdultContent(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.AdultContent, settings, update, SettingsSection.Providers, Strings.Settings_AdultCatalogContent,
        Strings.Settings_AppliesToWhatGameBananaMarks,
        Strings.Settings_NsfwAdultHideBlurShow,
        [(AdultContentPolicy.Hide, new(Strings.Common_Hide)), (AdultContentPolicy.Blur, new(Strings.Common_Blur)), (AdultContentPolicy.Show, new(Strings.Common_Show))],
        tiled: true);

    public static ChoiceSettingItem Language(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Language, settings, update, SettingsSection.Language, Strings.Settings_InterfaceLanguage,
        Strings.Settings_RequiresRestartingFrogLockTheChange,
        Strings.Settings_LanguageKeywords,
        [
            (AppLanguage.English, new("English") { Mark = "EN" }),
            (AppLanguage.Spanish, new("Español") { Mark = "ES" }),
            (AppLanguage.ChineseSimplified, new("简体中文") { Mark = "ZH" }),
            (AppLanguage.Russian, new("Русский") { Mark = "RU" }),
            (AppLanguage.PortugueseBrazil, new("Português (Brasil)") { Mark = "PT" }),
            (AppLanguage.German, new("Deutsch") { Mark = "DE" }),
            (AppLanguage.French, new("Français") { Mark = "FR" }),
            (AppLanguage.Polish, new("Polski") { Mark = "PL" }),
            (AppLanguage.Turkish, new("Türkçe") { Mark = "TR" }),
            (AppLanguage.Japanese, new("日本語") { Mark = "JA" }),
            (AppLanguage.Korean, new("한국어") { Mark = "KO" }),
            (AppLanguage.Ukrainian, new("Українська") { Mark = "UK" }),
        ], tiled: true);

    private static void ApplyAppearance(CurrentSettings settings)
    {
        if (Avalonia.Application.Current is { } application)
        {
            Desktop.Theme.Appearance.Of(settings).ApplyTo(application);
        }
    }

    public static StatusSettingItem Installation() => new(SettingsSection.Game, Strings.Settings_SelectedInstallation,
        Strings.Settings_WhereFrogLockAppliesYourProfiles,
        Strings.Settings_GameDeadlockSteamFolderPath);

    public static void ShowInstallation(StatusSettingItem item, InstallationState installations)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(installations);
        if (installations.Selected is not { } selected)
        {
            item.SetPill(StatusKind.Prepared, Strings.Common_NoInstallation);
            item.Value = null;
            item.Detail = Strings.Settings_TheLibraryWorksReadonlyUntil;
            item.Notice = null;
            return;
        }

        var apply = installations.Capabilities.Apply;
        var reason = CapabilityTexts.Reason(apply);
        item.Value = selected.Installation.Root;
        item.Detail = Localized.Format(Strings.Common_NativeSteamBuild, selected.Installation.BuildId);
        if (apply.IsAvailable)
        {
            item.SetPill(StatusKind.Applied, Strings.Common_CanApply);
            item.Notice = reason.Length > 0 ? reason : null;
        }
        else
        {
            item.SetPill(StatusKind.Failed, Strings.Common_CannotApply);
            item.Notice = apply.State == CapabilityState.PendingValidation ? $"{reason} {ReadOnlyNextStep}" : reason;
        }
    }

    public static StatusSettingItem Writes() => new(SettingsSection.Game, Strings.Settings_WriteToYourInstallations,
        Strings.Settings_WriteToYourInstallationsConsequence, Strings.Settings_WriteToYourInstallationsKeywords);

    public static void ShowWrites(StatusSettingItem item, InstallationState installations)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(installations);
        if (installations.Writes is { } writes)
        {
            item.SetPill(StatusKind.Applied, Strings.Settings_Allowed);
            item.Detail = Localized.Format(Strings.Settings_YouAllowedWritesOnAt, Formats.LongDate(writes.GrantedAt), Formats.Time(writes.GrantedAt));
            item.ActionText = Strings.Settings_RevokePermission;
        }
        else
        {
            item.SetPill(StatusKind.Prepared, Strings.Settings_NotAllowed);
            item.Detail = Strings.Settings_FrogLockDoesNotWriteToYourInstallations;
            item.ActionText = Strings.Settings_Allow;
        }
    }

    public static StatusSettingItem Isolation() => new(SettingsSection.Security, Strings.Settings_PackageIsolation,
        Strings.Settings_EachModFileOpensIn,
        Strings.Settings_SecurityAppcontainerSelftestCheckSandbox);

    public static void ShowIsolation(StatusSettingItem item, IsolationState? isolation)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.ActionText = Strings.Common_CheckNow;
        item.Action = isolation?.CheckCommand;
        switch (isolation)
        {
            case null:
                item.SetPill(StatusKind.Failed, Strings.Common_NotAvailable);
                item.Detail = Strings.Settings_CannotCheckWithoutAnOpen;
                break;
            case { IsChecking: true }:
                item.SetPill(StatusKind.InProgress, Strings.Settings_Checking);
                item.Detail = Strings.Settings_AnIsolatedTestProcessIs;
                break;
            case { Status: null }:
                item.SetPill(StatusKind.Unchecked, Strings.Common_NotChecked2);
                item.Detail = Strings.Settings_NotCheckedOnThisComputer;
                break;
            case { Status: { Availability: IsolationAvailability.Available } status }:
                item.SetPill(StatusKind.Applied, Strings.Common_Verified);
                item.Detail = Localized.Format(Strings.Settings_VerifiedOnAt, Formats.LongDate(status.CheckedAt), Formats.Time(status.CheckedAt), status.Mechanism);
                break;
            case { Status: { } status }:
                item.SetPill(StatusKind.Failed, Strings.Common_NotAvailable);
                item.Detail = Localized.Format(Strings.Settings_FailedTheCheckOnAt, Formats.LongDate(status.CheckedAt), Formats.Time(status.CheckedAt), status.Mechanism,
                    status.FailedCheck is { } check ? FailureTexts.Isolation(check, status.Reason) : status.Reason);
                break;
        }
    }
}
