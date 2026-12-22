using System.Globalization;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public static class Formats
{
    private static readonly string[] _units = ["B", "KB", "MB", "GB", "TB"];

    public static string Size(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < _units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? bytes.ToString("N0", CultureInfo.CurrentCulture) + " B"
            : value.ToString("0.0", CultureInfo.CurrentCulture) + " " + _units[unit];
    }

    public static string Date(DateTimeOffset at) => WithoutDots(at.ToLocalTime().ToString(Strings.Format_ShortDate, CultureInfo.CurrentCulture));

    public static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Countdown(TimeSpan left)
    {
        var seconds = Math.Max(1, (long)Math.Ceiling(left.TotalSeconds));
        return seconds < 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    public static string LongDate(DateTimeOffset at) => WithoutDots(at.ToLocalTime().ToString(Strings.Format_LongDate, CultureInfo.CurrentCulture));

    public static string DateTimeWithZone(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return Localized.Format(Strings.Format_DateTimeWithZone, LongDate(local), Time(local), local.ToString("zzz", CultureInfo.InvariantCulture));
    }

    public static string Percent(double fraction) => fraction.ToString("P0", CultureInfo.CurrentCulture);

    public static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    public static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.FirstOrDefault(char.IsLetterOrDigit))
            .Where(letter => letter != default)
            .Take(2)
            .Select(char.ToUpperInvariant));

    private static string WithoutDots(string date) => date.Replace(".", "", StringComparison.Ordinal);
}
