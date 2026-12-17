using System.Globalization;

namespace FrogLock.Infrastructure.Deployment;

internal static class FormatSchema
{
    public const string NewerVersion = "Este archivo se creó con una versión más nueva de FrogLock.";

    public static bool IsReadable(string found, string current, IReadOnlyCollection<string> requires) =>
        requires.Count == 0 && Major(found, current) is { } major && major == Major(current, current);

    public static bool IsSameFormat(string found, string current) => Major(found, current) is not null;

    private static int? Major(string schema, string current)
    {
        var name = current[..(current.IndexOf('/', StringComparison.Ordinal) + 1)];
        if (!schema.StartsWith(name, StringComparison.Ordinal))
        {
            return null;
        }

        var version = schema.AsSpan(name.Length);
        var dot = version.IndexOf('.');
        return dot > 0
            && int.TryParse(version[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(version[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? major
            : null;
    }
}
