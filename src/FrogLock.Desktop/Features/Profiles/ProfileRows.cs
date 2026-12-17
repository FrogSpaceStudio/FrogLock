using System.Globalization;
using FrogLock.Core.Library;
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

    public bool Equals(ProfileRow? other) => other is not null
        && Profile == other.Profile && Kind == other.Kind && StatusText == other.StatusText && ShortText == other.ShortText;

    public override int GetHashCode() => HashCode.Combine(Profile, Kind, StatusText, ShortText);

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

public sealed record ProfileTab(ProfileTabKind Kind, string Text);

public enum ProfileTabKind
{
    Content,
    History,
    Compare,
    Includes,
}

public sealed record ProfileOrder(bool Alphabetical, string Text);

public sealed record ContentRow(string Position, string Name)
{
    public string AccessibleName => $"{Position}. {Name}";
}

public sealed record RevisionRow(ProfileRevision Revision, string Title, string When, string Origin, string Count)
{
    public string AccessibleName => $"{Title}, {When}. {Origin}. {Count}";
}

public abstract record CompareSide(string Text)
{
    public sealed record InGame() : CompareSide(Strings.Profiles_WhatIsInTheGame);

    public sealed record Draft(Guid ProfileId, string Name) : CompareSide(Localized.Format(Strings.Profiles_Now, Name));

    public sealed record Revision(Guid ProfileId, Guid RevisionId, string Name, int Sequence)
        : CompareSide(Localized.Format(Strings.Profiles_Revision, Name, Sequence));
}

public sealed record DiffGroup(string Title, IReadOnlyList<DiffRow> Lines)
{
    public string Heading => string.Create(CultureInfo.InvariantCulture, $"{Title} ({Lines.Count})");
}

public sealed record DiffRow(string Name, string Positions)
{
    public string AccessibleName => $"{Name}, {Positions}";

    public static DiffRow Of(DiffLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var name = line.Name ?? Localized.Format(Strings.Profiles_NoLongerInTheLibrary, LabelOf(line.Set));
        var positions = (line.Before, line.After) switch
        {
            ({ } before, { } after) => Localized.Format(Strings.Profiles_Position, before + 1, after + 1),
            (null, { } after) => Localized.Format(Strings.Profiles_Position2, after + 1),
            ({ } before, null) => Localized.Format(Strings.Profiles_WasPosition, before + 1),
            _ => "",
        };
        return new DiffRow(name, positions);
    }

    private static string LabelOf(VpkSet set) =>
        set.Members.Count > 0 && set.Members[0].Label.Count > 0 ? string.Join('/', set.Members[0].Label) : Strings.Profiles_VPKSet;
}
