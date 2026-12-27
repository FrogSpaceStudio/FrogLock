using FrogLock.Core.Installations;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

internal sealed class AutoexecFile(AutoexecState autoexec, InstallationState installations)
{
    public const string Shown = "game/citadel/cfg/autoexec.cfg";

    public string? Folder => installations.Selected is { } selected ? Path.Join(selected.Installation.Root, "game", "citadel", "cfg") : null;

    public string? KeptText => autoexec.KeptAt is { } kept ? Localized.Format(Strings.Config_KeptAt, "autoexec.cfg", kept) : null;

    public (ConfigTone Tone, string? Text, bool CanRetry) State
    {
        get
        {
            var (reading, config) = (autoexec.Reading, installations.Capabilities.Config);
            return installations is { IsLoaded: true, Selected: null } ? (ConfigTone.Failed, CapabilityTexts.Reason(config), false)
                : installations.Selected is null ? (ConfigTone.Info, null, false)
                : reading?.Rejection is { } rejection ? (ConfigTone.Failed, AutoexecTexts.Rejection(rejection), true)
                : !config.IsAvailable && !AutoexecTexts.NeedsPermission(config) ? (ConfigTone.Failed, CapabilityTexts.Reason(config), false)
                : autoexec.Saving is AutoexecSaving.Waiting or AutoexecSaving.Saving
                    ? (ConfigTone.Saving, autoexec.WaitsForGameToClose ? Strings.Shell_AppliesWhenDeadlockCloses : Strings.Config_Saving, false)
                : autoexec.Problem is { } problem ? (ConfigTone.Failed, autoexec.IsUnread ? problem : Localized.Format(Strings.Config_NotSaved, problem), true)
                : reading is not { Block: AutoexecBlockState.InPlace or AutoexecBlockState.None } ? (ConfigTone.Info, null, false)
                : reading.Choices.Count == 0 ? (ConfigTone.Info, reading.FileExists ? null : Strings.Config_FileMissing, false)
                : (ConfigTone.Saved, installations.Capabilities.Game is GameRunState.Running or GameRunState.Starting ? Strings.Config_SavedGameOpen : Strings.Config_Saved, false);
        }
    }

    public (string Text, string Mine, string? Theirs)? Question => autoexec.IsAnswering ? null : autoexec.Reading?.Block switch
    {
        AutoexecBlockState.Edited => (Strings.Config_BlockEdited, Strings.Config_UseMine, Strings.Config_KeepTheirs),
        AutoexecBlockState.Missing => (Strings.Config_BlockMissing, Strings.Config_WriteAgain, Strings.Config_TurnThemOff),
        _ => null,
    };
}
