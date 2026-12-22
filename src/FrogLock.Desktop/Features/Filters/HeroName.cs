namespace FrogLock.Desktop.Features.Filters;

public static class HeroName
{
    public static bool Same(string? one, string? other) => one is not null && other is not null && Key(one) == Key(other);

    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = name.Replace("&", " and ", StringComparison.Ordinal).ToUpperInvariant()
            .Split([' ', '-', '_', '.', '\''], StringSplitOptions.RemoveEmptyEntries);
        return string.Concat((words is ["THE", _, ..] ? words[1..] : words).Select(word => string.Concat(word.Where(char.IsLetterOrDigit))));
    }
}
