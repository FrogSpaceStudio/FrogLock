using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Controls.Charts;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Stats;

public enum MatchChart
{
    SoulLead,
    Souls,
    Damage,
}

public enum ScoreView
{
    Summary,
    Combat,
    Economy,
}

public sealed record RichFigure(RichText Value, RichText Label);

public sealed record MatchTeam(int Number, string Name, bool IsBlue)
{
    public bool IsOrange => !IsBlue;

    public Tone Tone => IsBlue ? Tone.Blue : Tone.Orange;
}

public sealed record ObjectiveMark(double Seconds, int Lane, ObjectiveKind? Kind, bool IsBlue, string Spoken, RichText What)
{
    public bool IsBoss => Kind is null;

    public bool IsOrange => !IsBlue;
}

public sealed record MatchMinute(double At, string Time, RichText Kills, IReadOnlyList<ObjectiveMark> Objectives, RichText Lead)
{
    public string Spoken => string.Join(". ", new[] { Time, $"{Strings.Stats_Kills}: {Kills}" }.Concat(Objectives.Select(objective => objective.What.ToString()))
        .Append(Lead.ToString()).Where(part => part.Length > 0));
}

public sealed record ObjectiveLegend(ObjectiveKind? Kind, string Name)
{
    public bool IsBoss => Kind is null;
}

public sealed record MatchEvent(double Seconds, bool IsKill, ThumbnailSource? Head, string Time, RichText What, RichText Lead)
{
    public int Lane => IsKill ? 0 : 1;

    public string Spoken => $"{Time}: {What}. {Lead}";
}

public sealed record PlaceRow(string Place, bool IsPodium, string Label, string Value, IReadOnlyList<PlaceOwner> Owners, string Best, ThumbnailSource? BestHead)
{
    public string Spoken => $"{Label}: {Value}, {Place}";
}

public sealed record ScoreColumns(string First, string Second, string Bar, string Last);

public sealed record ScoreCells(RichText First, string Second, bool SecondIsBest, string Bar, double Share, bool BarIsBest, string Last, bool LastIsBest);

public sealed partial class ScoreTeam(MatchTeam team, bool won, string? tag, string kills, RichText summary, bool isMirrored, IReadOnlyList<ScoreRow> players) : ObservableObject
{
    public MatchTeam Team => team;

    public bool Won => won;

    public string Result => won ? Strings.Stats_TeamWon : Strings.Stats_TeamLost;

    public string? Tag => tag;

    public string Kills => kills;

    public RichText Summary => summary;

    public bool IsMirrored => isMirrored;

    public IReadOnlyList<ScoreRow> Players => players;

    [ObservableProperty]
    public partial ScoreColumns? Columns { get; internal set; }

    public string Spoken => $"{team.Name}: {Result}, {Strings.Stats_Kills} {kills}, {summary}";
}

public sealed partial class ScoreRow(MatchPlayer player, MatchTeam team, string name, string heroLine, ThumbnailSource? head, string? tag, bool isProfile, bool isMvp,
    IReadOnlyList<ItemChip> items) : ObservableObject
{
    internal MatchPlayer Player => player;

    public MatchTeam Team => team;

    public string Name => name;

    public string HeroLine => heroLine;

    public ThumbnailSource? Head => head;

    public string? Tag => tag;

    public bool IsProfile => isProfile;

    public bool IsMvp => isMvp;

    public IReadOnlyList<ItemChip> Items => items;

    public bool CanOpen => player.Account is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial ScoreCells? Cells { get; internal set; }

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    internal Action<ScoreRow>? Opened { get; init; }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            Opened?.Invoke(this);
        }
    }

    [ObservableProperty]
    public partial PlayerMatch? Detail { get; internal set; }

    internal ScoreColumns? Columns { get; set; }

    public string Spoken
    {
        get
        {
            var said = new List<string> { name, heroLine };
            if (tag is not null)
            {
                said.Add(tag);
            }

            if (isMvp)
            {
                said.Add(Strings.Stats_Mvp);
            }

            if (Cells is { } cells && Columns is { } columns)
            {
                said.AddRange([$"{columns.First} {cells.First}", $"{columns.Second} {cells.Second}", $"{columns.Bar} {cells.Bar}", $"{columns.Last} {cells.Last}"]);
            }

            return string.Join(", ", said);
        }
    }
}

public sealed record PurchaseChip(ThumbnailSource? Image, string Time, bool IsGone, string? Mark, string Spoken);

public sealed record AbilityCell(int? Level, bool IsBlue)
{
    public bool IsUnlock => Level == 0;

    public bool IsUpgrade => Level > 0;

    public bool IsOrange => !IsBlue;

    public string Text => Level is > 0 and var level ? Formats.Count(level) : "";
}

public sealed record AbilityRow(string Name, ThumbnailSource? Icon, IReadOnlyList<AbilityCell> Cells, string Spoken);

public sealed record RivalDuel(string Rival, ThumbnailSource? Head, int Kills, int Deaths)
{
    public string Spoken => $"{Rival}: {Localized.Format(Strings.Stats_Duel, Kills, Deaths)}";
}

public sealed record NumberRow(string Label, string Value, string Place, bool IsPodium);

public sealed partial class PlayerMatch(string title, string profileText, ICommand openProfile, IReadOnlyList<PurchaseChip> build, string buildSummary,
    IReadOnlyList<RivalDuel> duels, string duelsHint, IReadOnlyList<NumberRow> numbers, string numbersHint) : ObservableObject
{
    public string Title => title;

    public string ProfileText => profileText;

    public ICommand OpenProfile => openProfile;

    public IReadOnlyList<PurchaseChip> Build => build;

    public string BuildSummary => buildSummary;

    public IReadOnlyList<RivalDuel> Duels => duels;

    public string DuelsHint => duelsHint;

    public IReadOnlyList<NumberRow> Numbers => numbers;

    public string NumbersHint => numbersHint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoAbilities))]
    public partial IReadOnlyList<AbilityRow>? Abilities { get; internal set; }

    public bool HasNoAbilities => Abilities is { Count: 0 };
}
