using System.Globalization;
using System.Windows.Input;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Controls.Charts;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Stats;

public static class StatsFormat
{
    public static string OneDecimal(double value) => value.ToString("0.0", CultureInfo.CurrentCulture);

    public static string Whole(double value) => Math.Round(value).ToString("N0", CultureInfo.CurrentCulture);

    public const string Nothing = "—";

    public static string Thousands(double value) => (Math.Abs(value) >= 1000
        ? Localized.Format(Strings.Stats_Thousands, (value / 1000).ToString("0.0", CultureInfo.CurrentCulture))
        : Whole(value)).Replace('-', '−');

    public static string Percent(double fraction) => Formats.Percent(fraction).Replace(' ', '\u00A0');

    public static string Clock(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    public static string Played(TimeSpan time) => time.TotalHours >= 1
        ? Localized.Format(Strings.Stats_Hours, Whole(time.TotalHours))
        : Localized.Format(Strings.Stats_Minutes, Whole(time.TotalMinutes));

    public static RichText Kda(int kills, int deaths, int assists) => RichText.Format("{0} / {1} / {2}", kills,
        RichText.Of(Formats.Count(deaths), Tone.Bad), RichText.Of(Formats.Count(assists), Tone.Soft));

    public static RichText? Delta(double difference, Func<double, string> format, double threshold) => Math.Abs(difference) < threshold
        ? null
        : RichText.Of((difference > 0 ? "▲ " : "▼ ") + format(Math.Abs(difference)), difference > 0 ? Tone.Good : Tone.Bad);

    public static string HalfText => Percent(0.5);

    public static RichText Rate(double winRate) => RichText.Of(Percent(winRate), winRate >= 0.5 ? Tone.Good : Tone.Bad);

    public static RichText Record(string format, int wins, int losses) => RichText.Format(format, RichText.Of(Formats.Count(wins), Tone.Good),
        RichText.Of(Formats.Count(losses), Tone.Bad));

    public static RichText WithSign(double difference, Func<double, string> format)
    {
        var sign = Math.Sign(Math.Round(difference * 100));
        return RichText.Of((sign > 0 ? "+" : sign < 0 ? "−" : "") + format(Math.Abs(difference)), sign > 0 ? Tone.Good : sign < 0 ? Tone.Bad : Tone.Soft);
    }

    public static RichText StripLegend => RichText.Format(Strings.Stats_StripLegend, RichText.Of(Strings.Stats_Win, Tone.Win), RichText.Of(Strings.Stats_Loss, Tone.Loss));

    public static string MatchNumber(long match) => match.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ');

    public static string Points(double fractionDifference) => Localized.Format(Strings.Stats_Points, Whole(fractionDifference * 100));

    public static string InSentence(string label) =>
        label.Length < 2 || char.IsUpper(label[1]) || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de"
            ? label
            : char.ToLower(label[0], CultureInfo.CurrentCulture) + label[1..];
}

public sealed record StatsFigure(RichText Value, string Label, bool IsWord = false)
{
    public StatsFigure(string value, string label)
        : this(RichText.Plain(value), label)
    {
    }
}

public sealed record MatchRow(
    long MatchId,
    bool Won,
    string Hero,
    ThumbnailSource? Head,
    string Context,
    string Stamp,
    RichText Result,
    string Duration,
    RichText Kda,
    string KdaRatio,
    string Souls,
    string Pace,
    string LastHits,
    string When,
    double Versus,
    RichText VersusText,
    bool IsBest,
    ICommand Open)
{
    public IReadOnlyList<bool> Mark => [Won];

    public string Spoken => Localized.Format(Strings.Stats_MatchSpoken, Hero, Result, Kda, Duration, When);
}

public sealed record MatchDay(string Title, RichText Summary, IReadOnlyList<bool> Results, IReadOnlyList<MatchRow> Matches);

public sealed record FigureCard(string Label, string Value, RichText Detail, RichText? Delta, RichText? Foot, IReadOnlyList<double>? Series = null,
    double Reference = double.NaN, IReadOnlyList<bool>? Results = null)
{
    public bool HasSeries => Series is { Count: > 1 };

    public bool HasResults => Results is { Count: > 0 };

    public bool HasFoot => Foot is not null;
}

public sealed record VersusRow(string Label, string Value, string Median, double Position, string Place, bool IsAhead)
{
    public const double BandLow = 25;
    public const double BandHigh = 75;
    public const double Middle = 50;

    public string Spoken => $"{Label}: {Value}. {Place}. {Median}";
}

public sealed record HeroRow(
    int HeroId,
    string Name,
    ThumbnailSource? Head,
    string Played,
    string Summary,
    int Matches,
    int Wins,
    double WinRate,
    RichText WinRateText,
    bool FewMatches,
    string Kda,
    string SoulsPerMinute,
    string DamagePerMinute,
    string Accuracy,
    string? Mods,
    ICommand Open)
{
    public bool HasMods => Mods is not null;

    public string Spoken => Localized.Format(Strings.Stats_HeroSpoken, Name, Matches, WinRateText, Kda);
}

public sealed record PeerRow(string Name, string Initials, ThumbnailSource? Avatar, string Detail, double WinRate, RichText WinRateText, double With,
    double Without, RichText? Difference, IReadOnlyList<bool> Results, bool FewMatches, ICommand Open)
{
    internal static double Position(double winRate) => (winRate - 0.2) / 0.6 * 100;

    public string Spoken => Difference is null ? $"{Name}: {Detail}, {WinRateText}" : $"{Name}: {Detail}, {WinRateText}, {Difference}";
}

public sealed record ItemChip(string Name, ThumbnailSource? Image, string Caption, bool Faded);

public sealed record MatchupRow(string Name, ThumbnailSource? Head, RichText Record);

public sealed record HeroChoice(int HeroId, string Name, ThumbnailSource? Head) : StatsOption(Name)
{
    public bool HasHead => Head is not null;
}

public sealed record SessionLabel(string Position, RichText WinRate, string Matches, string Spoken);

public abstract record StatsOption(string Text);

public sealed record StatsChoice<T>(T Value, string Text) : StatsOption(Text);

public enum StatsTab
{
    Overview,
    Matches,
    Heroes,
    Peers,
}

public enum StatsPhase
{
    NoAccount,
    Loading,
    Ready,

    Failed,

    Withdrawn,
}

public sealed record PlayerChoice(SteamAccountId? Account, string Name, string Detail, ThumbnailSource? Avatar, ICommand Choose, bool IsCurrent = false)
{
    public string Initials => Formats.Initials(Name);

    public bool IsMatch => Account is null;

    public string Spoken => $"{Name}: {Detail}";
}

public sealed class StatsImages(RequestThumbnail? request)
{
    public ThumbnailSource? Of(Uri? image, ThumbnailSpec spec) =>
        request is not null && image is not null && request.Accepts(image) ? new ThumbnailSource(request, image, spec) : null;

    public ThumbnailSource? LargeAvatar(PlayerCard player) => Of(player?.LargeAvatar ?? player?.Avatar, ThumbnailSpec.Card);

    public ThumbnailSource? Head(HeroInfo hero) => Of(hero?.Head, ThumbnailSpec.Icon);

    public ThumbnailSource? Portrait(HeroInfo hero) => Of(hero?.Portrait, ThumbnailSpec.Card);

    public ThumbnailSource? Backdrop(HeroInfo hero) => Of(hero?.Backdrop, ThumbnailSpec.Hero);
}

public static class ChartData
{
    public static IReadOnlyList<SessionBar> Bars(IEnumerable<SessionPosition> positions) =>
        positions.Select(position => new SessionBar(position.WinRate, position.Matches)).ToList();
}

public static class StatsConverters
{
    public static Avalonia.Data.Converters.FuncValueConverter<bool, double> FadedOpacity { get; } = new(faded =>
        !faded ? 1 : Avalonia.Application.Current?.TryGetResource("DimmedOpacity", null, out var value) == true && value is double opacity ? opacity : 1);

    public static Avalonia.Data.Converters.FuncValueConverter<ObjectiveKind?, Avalonia.Media.Geometry?> ObjectiveIcon { get; } = new(kind =>
        Avalonia.Application.Current?.TryGetResource(kind switch
        {
            ObjectiveKind.Guardian => "IconGuardian",
            ObjectiveKind.Walker => "IconWalker",
            ObjectiveKind.BaseGuardian => "IconBaseGuardian",
            ObjectiveKind.Shrine => "IconShrine",
            ObjectiveKind.Patron => "IconCrown",
            _ => "IconMidBoss",
        }, null, out var icon) == true ? icon as Avalonia.Media.Geometry : null);
}
