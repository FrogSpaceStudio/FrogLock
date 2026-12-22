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

    public static string Percent(double fraction) => Formats.Percent(fraction);

    public static string Clock(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : duration.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    public static string Played(TimeSpan time) => time.TotalHours >= 1
        ? Localized.Format(Strings.Stats_Hours, Whole(time.TotalHours))
        : Localized.Format(Strings.Stats_Minutes, Whole(time.TotalMinutes));

    public static string Kda(int kills, int deaths, int assists) => Localized.Format(Strings.Stats_KdaTriple, kills, deaths, assists);

    public static string? Delta(double difference, Func<double, string> format, double threshold)
    {
        if (Math.Abs(difference) < threshold)
        {
            return null;
        }

        return (difference > 0 ? "↑ " : "↓ ") + format(Math.Abs(difference));
    }

    public static string MatchNumber(long match) => match.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ');

    public static string Points(double fractionDifference) => Localized.Format(Strings.Stats_Points, Whole(fractionDifference * 100));

    public static string InSentence(string label) =>
        label.Length < 2 || char.IsUpper(label[1]) || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de"
            ? label
            : char.ToLower(label[0], CultureInfo.CurrentCulture) + label[1..];
}

public sealed record StatsFigure(string Value, string Label);

public sealed record MatchRow(
    long MatchId,
    bool Won,
    string Hero,
    ThumbnailSource? Head,
    string Context,
    string Result,
    string Duration,
    string Kda,
    string KdaRatio,
    string Souls,
    string LastHits,
    string When,
    string Stamp,
    double VersusAverage,
    string VersusText,
    bool IsBest,
    ICommand Open)
{
    public bool Lost => !Won;

    public IReadOnlyList<bool> Mark => [Won];

    public string Spoken => Localized.Format(Strings.Stats_MatchSpoken, Hero, Result, Kda, Duration, When);
}

public sealed record MatchDay(string Title, string Summary, IReadOnlyList<bool> Results, IReadOnlyList<MatchRow> Matches);

public sealed record FigureCard(string Label, string Value, string Detail, string? Delta, IReadOnlyList<double>? Series, double Reference, string? Median)
{
    public bool HasSeries => Series is { Count: > 1 };

    public bool HasMedian => Median is not null;
}

public sealed record VersusRow(string Label, string Value, string Median, double Position, string Place, double BandLow = 25, double BandHigh = 75,
    double Reference = 50);

public sealed record HeroRow(
    int HeroId,
    string Name,
    ThumbnailSource? Head,
    string Played,
    int Matches,
    double MatchesShare,
    double WinRate,
    string WinRateText,
    bool FewMatches,
    string Kda,
    string SoulsPerMinute,
    string DamagePerMinute,
    string Accuracy,
    string? Mods)
{
    public bool HasMods => Mods is not null;

    public string Spoken => Localized.Format(Strings.Stats_HeroSpoken, Name, Matches, WinRateText, Kda);
}

public sealed record PeerRow(string Name, string Initials, ThumbnailSource? Avatar, string Detail, int Matches, string WinRate, double WithPosition,
    double WithoutPosition, string Difference, IReadOnlyList<bool> Results, bool FewMatches, ICommand Open)
{
    public string Spoken => Difference.Length == 0 ? $"{Name}: {Detail}, {WinRate}" : $"{Name}: {Detail}, {WinRate}, {Difference}";
}

public sealed record ItemChip(string Name, ThumbnailSource? Image, string Caption, bool Faded);

public sealed record MatchupRow(string Name, ThumbnailSource? Head, string Record, double WinRate);

public sealed record SessionLabel(string Position, string WinRate, string Matches, string Spoken);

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
    public string Initials => Account is null ? "#" : Formats.Initials(Name);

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

    public static Avalonia.Data.Converters.FuncValueConverter<bool, IReadOnlyList<bool>> OneResult { get; } = new(won => [won]);
}
