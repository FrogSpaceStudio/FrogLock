using System.Security.Cryptography;

namespace FrogLock.Setup;

internal static class Checksums
{
    public const string FileName = "SHA256SUMS";

    private const int HashLength = 64;

    public static Dictionary<string, string>? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(path).Where(line => line.Length > 0))
        {
            var hash = line.Length > HashLength + 2 && line.AsSpan(HashLength, 2) is "  " ? line[..HashLength] : "";
            var relative = hash.Length == HashLength ? RelativePath(line[(HashLength + 2)..]) : null;
            if (relative is null || !hash.All(char.IsAsciiHexDigitLower) || !files.TryAdd(relative, hash))
            {
                throw new SetupRefusedException(Refusal.UnreadableChecksumLine, path, line);
            }
        }

        return files;
    }

    public static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static List<string> Unlisted(string folder)
    {
        var listed = Read(folder);
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(folder, file) is var relative
                && !relative.Equals(FileName, StringComparison.OrdinalIgnoreCase)
                && listed?.ContainsKey(relative) != true)
            .ToList();
    }

    private static string? RelativePath(string text)
    {
        var segments = text.Split('/');
        return segments.All(segment => segment.Length > 0 && segment is not ("." or "..")
            && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            ? Path.Combine(segments)
            : null;
    }
}
