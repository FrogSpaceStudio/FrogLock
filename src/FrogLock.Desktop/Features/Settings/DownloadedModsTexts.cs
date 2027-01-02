using FrogLock.Core.Migration;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Migration;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

internal static class DownloadedModsTexts
{
    private const string Between = " · ";

    public static string Line(int mods, int inGame, long leftovers) => string.Join(Between, new[]
    {
        MigrationTexts.Mods(mods),
        Localized.Format(Strings.Settings_ModsInGame, Formats.Count(inGame)),
        leftovers > 0 ? Localized.Format(Strings.Settings_Leftovers, Formats.Size(leftovers)) : null,
    }.OfType<string>());

    public static string State(OtherMod mod) => string.Join(Between, new[]
    {
        mod.IsLoaded ? Strings.Common_InGame : Strings.Settings_NotLoaded,
        mod.Manager is null ? mod.Files[0].Path : null,
        mod.AlsoIn.Count > 0 ? Localized.Format(Strings.Settings_AlsoIn, Names(mod.AlsoIn)) : null,
        mod.SharedWith.Count > 0 ? Localized.Format(Strings.Settings_AlsoUsedBy, Names(mod.SharedWith)) : null,
    }.OfType<string>());

    public static string Progress(ModRemoval removal) => removal.What.Count == 0 ? Strings.Settings_RemovingLeftovers
        : Localized.Format(Strings.Settings_Removing, Formats.Count(removal.Done), Formats.Count(removal.What.Count));

    public static string Result(ModRemoval removal) => string.Join(' ', new[]
    {
        removal.What.Count == 0 ? null
            : removal.Removed == 0 ? Strings.Settings_RemovedNone
            : MigrationTexts.Counted(removal.Removed, Strings.Settings_RemovedOne, Strings.Settings_Removed),
        removal.FreedBytes > 0 ? Localized.Format(Strings.Settings_FreedNow, Formats.Size(removal.FreedBytes)) : null,
        removal.WaitingBytes > 0 ? Localized.Format(Strings.Settings_FreedLater, Formats.Size(removal.WaitingBytes)) : null,
        removal.RecycledBytes > 0 ? Localized.Format(Strings.Settings_InRecycleBin, Formats.Size(removal.RecycledBytes)) : null,
        removal.KeptFiles > 0 ? MigrationTexts.Counted(removal.KeptFiles, Strings.Settings_KeptOne, Strings.Settings_Kept) : null,
        removal.Stopped ? Strings.Settings_RemovalStopped : null,
        removal.Failure is { } failure ? FailureTexts.Of(failure) : null,
        removal is { What.Count: 0, FreedBytes: 0, WaitingBytes: 0, Failure: null } ? Strings.Settings_NothingToFree : null,
    }.OfType<string>());

    public static string Names(IEnumerable<ModManager> managers) => string.Join(", ", managers.Select(manager => MigrationTexts.NameOf(manager)));
}
