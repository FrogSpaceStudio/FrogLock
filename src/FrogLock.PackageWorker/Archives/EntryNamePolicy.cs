using System.Buffers;
using System.Collections.Frozen;
using System.Text;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Archives;

internal static class EntryNamePolicy
{
    private static readonly FrozenSet<string> _reservedNames = new[]
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> _invalidCharacters = SearchValues.Create("<>\"|?*");

    public static ProblemKind? Check(string name, JobLimits limits)
    {
        if (name.Length == 0)
        {
            return ProblemKind.InvalidName;
        }

        if (IsSeparator(name[0]))
        {
            return name.Length > 1 && IsSeparator(name[1]) ? ProblemKind.UncPath : ProblemKind.AbsolutePath;
        }

        if (name.Length > 1 && char.IsAsciiLetter(name[0]) && name[1] == ':')
        {
            return ProblemKind.AbsolutePath;
        }

        var segments = Segments(name);
        if (segments.Contains(".."))
        {
            return ProblemKind.Traversal;
        }

        if (name.Contains(':', StringComparison.Ordinal))
        {
            return ProblemKind.AlternateDataStream;
        }

        if (segments.Any(IsReserved))
        {
            return ProblemKind.ReservedName;
        }

        if (!IsWellFormed(name) || segments.Any(IsInvalid))
        {
            return ProblemKind.InvalidName;
        }

        if (segments.Length > limits.MaxPathSegments)
        {
            return ProblemKind.PathTooDeep;
        }

        return name.Length > limits.MaxPathLength ? ProblemKind.PathTooLong : null;
    }

    public static bool IsDirectory(string name) => name.Length > 0 && IsSeparator(name[^1]);

    public static string CollisionKey(string name) =>
        TrimDirectorySeparator(name).Replace('\\', '/').Normalize(NormalizationForm.FormC).ToUpperInvariant();

    private static string[] Segments(string name) => TrimDirectorySeparator(name).Split('/', '\\');

    private static string TrimDirectorySeparator(string name) => IsDirectory(name) ? name[..^1] : name;

    private static bool IsSeparator(char c) => c is '/' or '\\';

    private static bool IsReserved(string segment)
    {
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
        return _reservedNames.Contains(stem);
    }

    private static bool IsInvalid(string segment) =>
        segment.Length == 0
        || segment == "."
        || segment[^1] is '.' or ' '
        || segment.AsSpan().IndexOfAny(_invalidCharacters) >= 0
        || segment.Any(char.IsControl);

    private static bool IsWellFormed(string name)
    {
        try
        {
            _ = name.Normalize(NormalizationForm.FormC);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
