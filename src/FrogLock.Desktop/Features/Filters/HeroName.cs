using System.Globalization;

namespace FrogLock.Desktop.Features.Filters;

public static class HeroName
{
    public static bool Same(string? one, string? other) => one is not null && other is not null && Key(one) == Key(other);

    public static bool Matches(string name, string typed)
    {
        ArgumentNullException.ThrowIfNull(name);
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IsPrefix(name, typed, Loose)
            || name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => compare.IsPrefix(word, typed, Loose));
    }

    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = name.Replace("&", " and ", StringComparison.Ordinal).ToUpperInvariant()
            .Split([' ', '-', '_', '.', '\''], StringSplitOptions.RemoveEmptyEntries);
        return string.Concat((words is ["THE", _, ..] ? words[1..] : words).Select(word => string.Concat(word.Where(char.IsLetterOrDigit))));
    }
}
