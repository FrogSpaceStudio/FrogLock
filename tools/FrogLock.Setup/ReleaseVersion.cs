using System.Globalization;

namespace FrogLock.Setup;

internal static class ReleaseVersion
{
    public static int? Compare(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0;
        }

        if (!TryParse(left, out var leftCore, out var leftSuffix) || !TryParse(right, out var rightCore, out var rightSuffix))
        {
            return null;
        }

        var core = leftCore.CompareTo(rightCore);
        if (core != 0)
        {
            return core;
        }

        return (leftSuffix, rightSuffix) switch
        {
            ([], []) => 0,
            ([], _) => 1,
            (_, []) => -1,
            _ => CompareSuffixes(leftSuffix, rightSuffix),
        };
    }

    private static bool TryParse(string text, out Version core, out string[] suffix)
    {
        var build = text.Split('+')[0];
        var dash = build.IndexOf('-', StringComparison.Ordinal);
        suffix = dash < 0 ? [] : build[(dash + 1)..].Split('.');
        return Version.TryParse(dash < 0 ? build : build[..dash], out core!) && suffix.All(part => part.Length > 0);
    }

    private static int CompareSuffixes(string[] left, string[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var leftNumber = int.TryParse(left[i], NumberStyles.None, CultureInfo.InvariantCulture, out var a);
            var rightNumber = int.TryParse(right[i], NumberStyles.None, CultureInfo.InvariantCulture, out var b);
            var order = (leftNumber, rightNumber) switch
            {
                (true, true) => a.CompareTo(b),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(left[i], right[i]),
            };
            if (order != 0)
            {
                return order;
            }
        }

        return left.Length.CompareTo(right.Length);
    }
}
