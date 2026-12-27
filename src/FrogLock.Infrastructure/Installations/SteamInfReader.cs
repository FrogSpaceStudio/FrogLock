using System.Globalization;

namespace FrogLock.Infrastructure.Installations;

internal static class SteamInfReader
{
    public const int MaxBytes = 4096;

    private static ReadOnlySpan<byte> Key => "ClientVersion="u8;

    public static int? ReadVersion(string citadel)
    {
        try
        {
            using var stream = new FileStream(
                Path.Join(citadel, "steam.inf"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            var text = new byte[MaxBytes + 1];
            var length = stream.ReadAtLeast(text, text.Length, throwOnEndOfStream: false);
            return length > MaxBytes ? null : VersionIn(text.AsSpan(0, length));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static int? VersionIn(ReadOnlySpan<byte> text)
    {
        foreach (var range in text.Split((byte)'\n'))
        {
            var line = text[range].TrimEnd(" \t\r"u8);
            if (line.StartsWith(Key) && !line[Key.Length..].ContainsAnyExceptInRange((byte)'0', (byte)'9')
                && int.TryParse(line[Key.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                return version;
            }
        }

        return null;
    }
}
