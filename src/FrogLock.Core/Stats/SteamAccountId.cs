using System.Globalization;

namespace FrogLock.Core.Stats;

public readonly record struct SteamAccountId
{
    public const ulong SteamId64Base = 76561197960265728UL;

    public SteamAccountId(uint value)
    {
        if (value == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Cero no es una cuenta de Steam.");
        }

        Value = value;
    }

    public uint Value { get; }

    public ulong SteamId64 => SteamId64Base + Value;

    public static SteamAccountId? Parse(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || Uri.TryCreate("https://" + trimmed, UriKind.Absolute, out uri))
        {
            if (uri.Host is "steamcommunity.com" or "www.steamcommunity.com")
            {
                var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                return segments is ["profiles", var id, ..] ? FromNumber(id) : null;
            }
        }

        if (trimmed.StartsWith("[U:1:", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(']'))
        {
            return FromNumber(trimmed[5..^1]);
        }

        return FromNumber(trimmed);
    }

    public static SteamAccountId? FromStored(long value) => value is > 0 and <= uint.MaxValue ? new SteamAccountId((uint)value) : null;

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    private static SteamAccountId? FromNumber(string digits)
    {
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit) || !ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        if (number is > 0 and <= uint.MaxValue)
        {
            return new SteamAccountId((uint)number);
        }

        var account = number - SteamId64Base;
        return number > SteamId64Base && account <= uint.MaxValue ? new SteamAccountId((uint)account) : null;
    }
}
