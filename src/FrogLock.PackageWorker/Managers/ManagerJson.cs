using System.Globalization;
using System.Text;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Managers;

internal static class ManagerJson
{
    private static readonly JsonDocumentOptions _options = new() { MaxDepth = 64 };

    public static JsonElement? Parse(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            var text = bytes.Span.StartsWith("\uFEFF"u8) ? bytes[3..] : bytes;
            using var document = JsonDocument.Parse(text, _options);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonElement? Get(this JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var found) && found.ValueKind != JsonValueKind.Null ? found : null;

    public static JsonElement? Get(this JsonElement element, string name) => Get((JsonElement?)element, name);

    public static IEnumerable<JsonElement> Items(this JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];

    public static IEnumerable<string> Texts(this JsonElement? element) =>
        element.Items().Select(item => ((JsonElement?)item).Text()).OfType<string>();

    public static IEnumerable<JsonProperty> Fields(this JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Object } value ? value.EnumerateObject() : [];

    public static bool IsObject(this JsonElement? element) => element is { ValueKind: JsonValueKind.Object };

    public static bool IsTrue(this JsonElement? element) => element is { ValueKind: JsonValueKind.True };

    public static bool IsFalse(this JsonElement? element) => element is { ValueKind: JsonValueKind.False };

    public static string? Text(this JsonElement? element) => element is { ValueKind: JsonValueKind.String } value ? SafeString(value) : null;

    public static long? Id(this JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Number } number && number.TryGetInt64(out var value) && value > 0 ? value : ParseId(element.Text());

    public static long? ParseId(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static double? Number(this JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Number } number && number.TryGetDouble(out var value) && double.IsFinite(value) ? value : null;

    public static string? Name(this JsonElement? element)
    {
        if (element.Text() is not { } text)
        {
            return null;
        }

        var clean = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (clean.Length > 0 && clean[^1] != ' ')
                {
                    clean.Append(' ');
                }
            }
            else if (IsShown(rune))
            {
                clean.Append(rune.ToString());
            }

            if (clean.Length > ManagerLimits.MaxName - 2)
            {
                break;
            }
        }

        var name = clean.ToString().Trim();
        return name.Length == 0 ? null : name;
    }

    public static string? Sha256(this JsonElement? element) =>
        element.Text() is { Length: 64 } text && text.All(char.IsAsciiHexDigit) ? text.ToLowerInvariant() : null;

    public static string? VpkPath(string? folder, string? name)
    {
        if (folder is null || name is null || name.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        var path = folder + "/" + name;
        return path.Length <= ManagerLimits.MaxPath && path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase) && path.Split('/').All(IsSegment) ? path : null;
    }

    private static bool IsSegment(string segment) =>
        segment.Length > 0 && segment is not ("." or "..") && !segment.Any(c => char.IsControl(c) || "\\:*?\"<>|".Contains(c, StringComparison.Ordinal));

    private static bool IsShown(Rune rune) => rune != Rune.ReplacementChar
        && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);

    private static string? SafeString(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
