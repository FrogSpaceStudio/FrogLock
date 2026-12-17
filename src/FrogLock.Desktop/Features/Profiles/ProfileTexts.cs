using System.Globalization;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Profiles;

public static class ProfileTexts
{
    public static string Mods(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? Strings.Common_Mod : Strings.Common_Mods)}");

    public static string InGame(InGameProfile inGame, Guid? chosen) => inGame switch
    {
        InGameProfile.Saved { Revision: var revision } when revision.Profile.Id == chosen =>
            Localized.Format(Strings.Profiles_Rev, revision.Sequence),
        InGameProfile.Saved { Revision: var revision } =>
            Localized.Format(Strings.Profiles_Rev2, revision.Profile.Name, revision.Sequence),
        InGameProfile.Empty => Strings.Profiles_NoFrogLockMods,
        InGameProfile.Unsaved => Strings.Profiles_NoMatchingSavedRevision,
        _ => Strings.Common_NotChecked,
    };

    public static string Activation(Profile target, Profile? current, InGameProfile inGame, IReadOnlyList<RevisionItem> targetItems)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targetItems);
        var kept = current is null || current.Id == target.Id ? "" : Localized.Format(Strings.Profiles_YourProfileIsNotChanged, current.Name);
        if (inGame is InGameProfile.NotChecked)
        {
            return Localized.Format(Strings.Profiles_ActivatingMakesItTheSelected, target.Name, kept);
        }

        var applied = inGame.Items.Select(item => item.EntryId).ToHashSet();
        var wanted = targetItems.Select(item => item.EntryId).ToHashSet();
        var removed = applied.Count(entry => !wanted.Contains(entry));
        var added = wanted.Count(entry => !applied.Contains(entry));
        var change = (removed, added) switch
        {
            (0, 0) => Strings.Profiles_WillNotRemoveOrAdd,
            (0, _) => Localized.Format(Strings.Profiles_WillAddToTheGame, Mods(added)),
            (_, 0) => Localized.Format(Strings.Profiles_WillRemoveFromTheGame, Mods(removed)),
            _ => Localized.Format(Strings.Profiles_WillRemoveFromTheGameAnd, Mods(removed), added),
        };
        return Localized.Format(Strings.Profiles_Activating, target.Name, change, kept);
    }
}
