using System.Globalization;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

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

    public static string Context(int mods, int heroes, bool pending) => (mods, heroes, pending) switch
    {
        (_, _, true) => $"{Mods(mods)} · {Strings.Profiles_NotAppliedYet}",
        (0, _, _) => Strings.Shell_NoModsYet,
        (_, 0, _) => Mods(mods),
        (_, 1, _) => $"{Mods(mods)} · {Strings.Profiles_OneHero}",
        _ => $"{Mods(mods)} · {Localized.Format(Strings.Profiles_HeroCount, heroes)}",
    };

    public static RichText Line(Profile profile, AppSnapshot snapshot, int mods)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return State(profile, snapshot, mods) + RichText.Plain(" · ") + RichText.Format(Strings.Profiles_CreatedOn, Day(profile.CreatedAt));
    }

    public static RichText State(Profile profile, AppSnapshot snapshot, int mods)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(snapshot);
        var saved = (snapshot.InGame as InGameProfile.Saved)?.Revision;
        var own = saved?.Profile.Id == profile.Id ? saved : null;
        var parts = new List<RichText>();
        if (profile.Id != snapshot.Chosen?.Id)
        {
            parts.Add(RichText.Plain(own is null ? Strings.Profiles_NotInGame : Strings.Profiles_StillInGame));
        }
        else if (snapshot.Plan is not { } plan)
        {
            parts.Add(RichText.Plain(Strings.Profiles_GameNotRead));
        }
        else if (!plan.Plan.IsEmpty)
        {
            parts.Add(snapshot.PendingEntries == 0 ? RichText.Plain(Strings.Shell_ChangesNotApplied) : RichText.Format(Strings.Profiles_UnappliedChanges, snapshot.PendingEntries));
            parts.Add(snapshot.InGame switch
            {
                InGameProfile.Saved { Revision: var other } when own is null => RichText.Format(Strings.Profiles_InGameLine, other.Profile.Name),
                InGameProfile.Empty => RichText.Format(Strings.Profiles_InGameLine, RichText.Plain(Strings.Profiles_NoFrogLockMods)),
                _ => RichText.Plain(Strings.Profiles_GameKeepsPrevious),
            });
        }
        else
        {
            parts.Add(mods == 0 ? RichText.Plain(Strings.Shell_NoModsYet) : RichText.Format(Strings.Profiles_ModsInGame, Mods(mods)));
            if (own is not null)
            {
                parts.Add(RichText.Format(Strings.Profiles_AppliedOn, $"{Day(own.SavedAt)}, {Formats.Time(own.SavedAt)}"));
            }
        }

        return parts.Aggregate((line, part) => line + RichText.Plain(" · ") + part);
    }

    private static string Day(DateTimeOffset at) => Formats.Date(at).Replace(' ', '\u00A0');

    public static string Activation(Profile target, Profile? current, InGameProfile inGame, IReadOnlyCollection<Guid> mods)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mods);
        var kept = current is null || current.Id == target.Id ? "" : Localized.Format(Strings.Profiles_YourProfileIsNotChanged, current.Name);
        if (inGame is InGameProfile.NotChecked)
        {
            return Localized.Format(Strings.Profiles_ActivatingMakesItTheSelected, target.Name, kept);
        }

        var applied = inGame.Items.Select(item => item.EntryId).ToHashSet();
        var removed = applied.Count(entry => !mods.Contains(entry));
        var added = mods.Distinct().Count(entry => !applied.Contains(entry));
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
