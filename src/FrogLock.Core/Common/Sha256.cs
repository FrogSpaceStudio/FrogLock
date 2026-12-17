using System.Diagnostics.CodeAnalysis;

namespace FrogLock.Core.Common;

public sealed record Sha256
{
    private const int HexLength = 64;

    private Sha256(string hex) => Hex = hex;

    public string Hex { get; }

    public static Sha256 FromHash(ReadOnlySpan<byte> hash) =>
        hash.Length == HexLength / 2
            ? new Sha256(Convert.ToHexStringLower(hash))
            : throw new ArgumentException($"Una huella SHA-256 tiene {HexLength / 2} bytes, no {hash.Length}.", nameof(hash));

    public static Sha256 Parse(string hex) =>
        TryParse(hex, out var value) ? value : throw new FormatException($"«{hex}» no es una huella SHA-256 en hexadecimal en minúscula.");

    public static bool TryParse([NotNullWhen(true)] string? hex, [NotNullWhen(true)] out Sha256? value)
    {
        value = hex is { Length: HexLength } && hex.All(char.IsAsciiHexDigitLower) ? new Sha256(hex) : null;
        return value is not null;
    }

    public override string ToString() => Hex;
}
