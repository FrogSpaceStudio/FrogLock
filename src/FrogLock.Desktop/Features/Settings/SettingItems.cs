using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public static class SettingItems
{
    public static ChoiceSettingItem Theme(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Theme, settings, update, SettingsSection.Look, ChoiceKind.Previews, "IconScreen", Strings.Settings_Theme, "",
        Strings.Settings_AppearanceDarkLightModeColor,
        [(ThemePreference.System, new(Strings.Settings_System)), (ThemePreference.Dark, new(Strings.Settings_Dark)), (ThemePreference.Light, new(Strings.Settings_Light))],
        _ => ApplyAppearance(settings));

    public static ChoiceSettingItem TextSize(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.TextSize, settings, update, SettingsSection.Look, ChoiceKind.Segments, "IconTextSize", Strings.Settings_TextSize,
        Strings.Settings_TextSizeLine, Strings.Settings_TextSizeKeywords,
        [.. Enum.GetValues<Core.Settings.TextSize>().Select(size => (size, new ChoiceOption(Formats.Percent(Desktop.Theme.Appearance.Scale(size)))))],
        _ => ApplyAppearance(settings));

    public static ChoiceSettingItem Contrast(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Contrast, settings, update, SettingsSection.Look, ChoiceKind.Segments, "IconContrast", Strings.Settings_HighContrast,
        Strings.Settings_HighContrastLine, Strings.Settings_HighContrastKeywords,
        [(ContrastPreference.System, new(Strings.Settings_SameAsSystem)), (ContrastPreference.High, new(Strings.Settings_Always))],
        _ => ApplyAppearance(settings), heading: Strings.Settings_Accessibility);

    public static ChoiceSettingItem Motion(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Motion, settings, update, SettingsSection.Look, ChoiceKind.Switch, "IconPause", Strings.Settings_ReduceMotion,
        Strings.Settings_ReduceMotionOn, $"{Strings.Settings_ReduceMotionKeywords} {Strings.Settings_ReduceMotionOn} {Strings.Settings_ReduceMotionOff}",
        [(MotionPreference.Full, new(Strings.Settings_Off)), (MotionPreference.Reduced, new(Strings.Settings_On))],
        _ => ApplyAppearance(settings), lineWhenOff: Strings.Settings_ReduceMotionOff);

    public static ChoiceSettingItem KeepInBackground(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Closing, settings, update, SettingsSection.General, ChoiceKind.Switch, "IconClock", Strings.Settings_KeepInBackground,
        Strings.Settings_KeepInBackgroundOn,
        $"{Strings.Settings_KeepInBackgroundKeywords} {Strings.Settings_KeepInBackgroundOn} {Strings.Settings_KeepInBackgroundOff} {Strings.Settings_KeepInBackgroundMore}",
        [(CloseBehavior.Quit, new(Strings.Settings_Off)), (CloseBehavior.KeepInBackground, new(Strings.Settings_On))],
        lineWhenOff: Strings.Settings_KeepInBackgroundOff, more: Strings.Settings_KeepInBackgroundMore);

    public static ChoiceSettingItem OpenWithWindows(ILoginStartup startup, ChoiceSettingItem keepInBackground) => ChoiceSettingItem.Switch(
        SettingsSection.General, "IconPower", Strings.Settings_OpenWithWindows,
        () => keepInBackground.IsOn ? Strings.Settings_OpenWithWindowsOn : Strings.Settings_OpenWithWindowsOnWithWindow, Strings.Settings_OpenWithWindowsOff,
        $"{Strings.Settings_OpenWithWindowsKeywords} {Strings.Settings_OpenWithWindowsOn} {Strings.Settings_OpenWithWindowsOnWithWindow} {Strings.Settings_OpenWithWindowsOff}",
        () => startup.Read() == LoginStartupState.On, startup.Change,
        () => startup.Read() == LoginStartupState.BlockedBySystem ? Strings.Settings_OpenWithWindowsBlocked : null);

    public static ChoiceSettingItem AdultContent(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.AdultContent, settings, update, SettingsSection.General, ChoiceKind.Segments, "IconEyeOff", Strings.Settings_AdultCatalogContent,
        Strings.Settings_AdultContentLine,
        Strings.Settings_NsfwAdultHideBlurShow,
        [(AdultContentPolicy.Hide, new(Strings.Common_Hide)), (AdultContentPolicy.Blur, new(Strings.Common_Blur)), (AdultContentPolicy.Show, new(Strings.Common_Show))],
        more: Strings.Settings_AppliesToWhatGameBananaMarks);

    public static ChoiceSettingItem Language(CurrentSettings settings, UpdateSetting update) => ChoiceSettingItem.For(
        SettingsRegistry.Language, settings, update, SettingsSection.General, ChoiceKind.Menu, "IconGlobe", Strings.Settings_Language,
        Strings.Settings_RequiresRestartingFrogLockTheChange,
        Strings.Settings_LanguageKeywords,
        [
            (AppLanguage.English, new("English")),
            (AppLanguage.Spanish, new("Español")),
            (AppLanguage.ChineseSimplified, new("简体中文")),
            (AppLanguage.Russian, new("Русский")),
            (AppLanguage.PortugueseBrazil, new("Português (Brasil)")),
            (AppLanguage.German, new("Deutsch")),
            (AppLanguage.French, new("Français")),
            (AppLanguage.Polish, new("Polski")),
            (AppLanguage.Turkish, new("Türkçe")),
            (AppLanguage.Japanese, new("日本語")),
            (AppLanguage.Korean, new("한국어")),
            (AppLanguage.Ukrainian, new("Українська")),
        ]);

    private static void ApplyAppearance(CurrentSettings settings)
    {
        if (Avalonia.Application.Current is { } application)
        {
            Desktop.Theme.Appearance.Of(settings).ApplyTo(application);
        }
    }

    public static StatusSettingItem Installation() => new(SettingsSection.Game, Strings.Settings_SelectedInstallation, "",
        Strings.Settings_GameDeadlockSteamFolderPath) { Icon = "IconFolder" };

    public static void ShowInstallation(StatusSettingItem item, InstallationState installations)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(installations);
        item.ActionText = installations.Selected is null ? Strings.Settings_ChooseInstallation : Strings.Settings_ChangeInstallation;
        if (installations.Selected is not { } selected)
        {
            item.SetPill(StatusKind.Prepared, Strings.Common_NoInstallation);
            item.Value = null;
            item.Line = Strings.Settings_TheLibraryWorksReadonlyUntil;
            item.Notice = null;
            return;
        }

        var apply = installations.Capabilities.Apply;
        var reason = CapabilityTexts.Reason(apply);
        item.Value = selected.Installation.Root;
        item.Line = Localized.Format(Strings.Settings_SteamBuild, selected.Installation.BuildId);
        if (apply.IsAvailable)
        {
            item.SetPill(StatusKind.Applied, Strings.Common_CanApply);
            item.Notice = reason.Length > 0 ? reason : null;
        }
        else if (apply.Reason is CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown)
        {
            var permit = Localized.Format(Strings.Settings_GivePermissionBelow, Strings.Settings_WriteToYourInstallations);
            item.SetPill(StatusKind.Prepared, Strings.Settings_PermissionMissing);
            item.Notice = apply.Reason == CapabilityReason.SteamLibrariesUnknown ? $"{Strings.Settings_SteamLibrariesUnreadable} {permit}" : permit;
        }
        else
        {
            item.SetPill(StatusKind.Failed, Strings.Common_CannotApply);
            item.Notice = reason;
        }
    }

    public static GamePermissionSettingItem Writes(InstallationState installations, Func<bool, Task> decide) => new(
        Strings.Settings_WriteToYourInstallations, Strings.Settings_WriteToYourInstallationsKeywords, Strings.Settings_WriteToYourInstallationsConsequence,
        Strings.Settings_WritesNotAllowed, Strings.Settings_WritePermissionWithdrawn, () => installations.Writes, decide) { Icon = "IconLibrary" };

    public static GamePermissionSettingItem ConfigWrites(InstallationState installations, Func<bool, Task> decide) => new(
        Strings.Settings_WriteToConfigFiles, Strings.Settings_WriteToConfigFilesKeywords, Strings.Settings_WriteToConfigFilesConsequence,
        Strings.Settings_ConfigWritesNotAllowed, Strings.Settings_ConfigPermissionWithdrawn, () => installations.ConfigWrites, decide) { Icon = "IconConfig" };

    public static StatusSettingItem Isolation() => new(SettingsSection.Privacy, Strings.Settings_PackageIsolation, "",
        Strings.Settings_SecurityAppcontainerSelftestCheckSandbox)
    {
        Icon = "IconBoxInBox",
        Heading = Strings.Settings_Security,
        More = Strings.Settings_EachModFileOpensIn,
    };

    public static void ShowIsolation(StatusSettingItem item, IsolationState? isolation)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.ActionText = Strings.Settings_Check;
        item.Action = isolation?.CheckCommand;
        switch (isolation)
        {
            case null:
                item.SetPill(StatusKind.Failed, Strings.Common_NotAvailable);
                item.Line = Strings.Settings_CannotCheckWithoutAnOpen;
                break;
            case { IsChecking: true }:
                item.SetPill(StatusKind.InProgress, Strings.Settings_Checking);
                item.Line = Strings.Settings_AnIsolatedTestProcessIs;
                break;
            case { Status: null }:
                item.SetPill(StatusKind.Unchecked, Strings.Common_NotChecked2);
                item.Line = Strings.Settings_NotCheckedOnThisComputer;
                break;
            case { Status: { Availability: IsolationAvailability.Available } status }:
                item.SetPill(StatusKind.Applied, Strings.Common_Verified);
                item.Line = Localized.Format(Strings.Settings_VerifiedOnAt, Formats.LongDate(status.CheckedAt), Formats.Time(status.CheckedAt), status.Mechanism);
                break;
            case { Status: { } status }:
                item.SetPill(StatusKind.Failed, Strings.Common_NotAvailable);
                item.Line = Localized.Format(Strings.Settings_FailedTheCheckOnAt, Formats.LongDate(status.CheckedAt), Formats.Time(status.CheckedAt), status.Mechanism,
                    status.FailedCheck is { } check ? FailureTexts.Isolation(check, status.Reason) : status.Reason);
                break;
        }
    }
}
