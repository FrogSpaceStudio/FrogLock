using System.Globalization;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Profiles;

public sealed record ProfileRow(Profile Profile, StatusKind Kind, string StatusText, string ShortText)
{
    public string Name => Profile.Name;

    public string AccessibleName => $"{Name}. {StatusText}";

    public string ModsText { get; init; } = "";

    public bool IsInGame { get; init; }

    public static ProfileRow Of(Profile profile, AppSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(snapshot);
        var chosen = profile.Id == snapshot.Chosen?.Id;
        var inGame = snapshot.InGame is InGameProfile.Saved saved && saved.Revision.Profile.Id == profile.Id ? saved.Revision : null;
        var unapplied = chosen && snapshot.Plan is { Plan.IsEmpty: false };
        return Status(profile, chosen, inGame, unapplied) with
        {
            ModsText = snapshot.ModCounts.GetValueOrDefault(profile.Id).ToString(CultureInfo.CurrentCulture),
            IsInGame = inGame is not null,
        };
    }

    private static ProfileRow Status(Profile profile, bool chosen, RevisionRef? inGame, bool unapplied) =>
        (chosen, inGame) switch
        {
            (true, { } revision) when unapplied => new ProfileRow(profile, StatusKind.Pending,
                Localized.Format(Strings.Profiles_SelectedChangesInGameRev, revision.Sequence), Strings.Profiles_ChosenNotApplied),
            (true, { } revision) => new ProfileRow(profile, StatusKind.Applied,
                Localized.Format(Strings.Profiles_SelectedInGameRev, revision.Sequence), Strings.Common_Chosen),
            (true, null) => new ProfileRow(profile, StatusKind.Pending, Strings.Profiles_SelectedNotApplied, Strings.Profiles_ChosenNotApplied),
            (false, { } revision) => new ProfileRow(profile, StatusKind.Applied,
                Localized.Format(Strings.Profiles_InGameRev, revision.Sequence), Strings.Common_InGame),
            _ => new ProfileRow(profile, StatusKind.Prepared, Strings.Profiles_Saved, Strings.Profiles_Saved),
        };
}
