using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FrogLock.Core.AppUpdate;

public sealed record SetupFile(string Name, Uri Url, long Size, string Sha256);

public sealed record ReleaseManifest(
    long Sequence,
    DateTimeOffset Published,
    DateTimeOffset Expires,
    AppVersion Version,
    IReadOnlyDictionary<string, string> Notes,
    SetupFile Setup,
    IReadOnlyList<string> Revokes)
{
    public const string Product = "FrogLock";

    public const string Platform = "win-x64";

    public const int MaxNotesLength = 4000;

    public const long MaxSetupBytes = 1L << 30;

    public string NotesFor(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (Notes.TryGetValue(current.Name, out var text))
            {
                return text;
            }
        }

        return Notes.TryGetValue("en", out var english) ? english : Notes.Values.FirstOrDefault() ?? "";
    }

    public byte[] ToJson()
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("product", Product);
            json.WriteString("platform", Platform);
            json.WriteNumber("sequence", Sequence);
            json.WriteString("published", Published.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            json.WriteString("expires", Expires.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            json.WriteString("version", Version.Text);
            json.WriteStartObject("notes");
            foreach (var (language, text) in Notes.OrderBy(note => note.Key, StringComparer.Ordinal))
            {
                json.WriteString(language, text);
            }

            json.WriteEndObject();
            json.WriteStartObject("setup");
            json.WriteString("name", Setup.Name);
            json.WriteString("url", Setup.Url.AbsoluteUri);
            json.WriteNumber("size", Setup.Size);
            json.WriteString("sha256", Setup.Sha256);
            json.WriteEndObject();
            json.WriteStartArray("revokes");
            foreach (var key in Revokes)
            {
                json.WriteStringValue(key);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return buffer.ToArray();
    }

    public static ReleaseManifest? Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (Text(root, "product") != Product || Text(root, "platform") != Platform
                || Number(root, "sequence") is not ({ } sequence and > 0)
                || Date(root, "published") is not { } published || Date(root, "expires") is not { } expires || expires <= published
                || AppVersion.Parse(Text(root, "version")) is not { } version
                || ReadNotes(root) is not { } notes
                || ReadSetup(root) is not { } setup
                || ReadRevokes(root) is not { } revokes)
            {
                return null;
            }

            return new ReleaseManifest(sequence, published, expires, version, notes, setup, revokes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, string>? ReadNotes(JsonElement root)
    {
        if (!root.TryGetProperty("notes", out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var notes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String || !IsLanguage(property.Name)
                || property.Value.GetString() is not { Length: <= MaxNotesLength } text)
            {
                return null;
            }

            notes[property.Name] = Plain(text);
        }

        return notes.ContainsKey("en") ? notes : null;
    }

    private static SetupFile? ReadSetup(JsonElement root)
    {
        if (!root.TryGetProperty("setup", out var element) || element.ValueKind != JsonValueKind.Object
            || Text(element, "name") is not { Length: > 0 and <= 128 } name || name.IndexOfAny(['/', '\\', ':']) >= 0
            || !Uri.TryCreate(Text(element, "url"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(url.UserInfo)
            || Number(element, "size") is not ({ } size and > 0 and <= MaxSetupBytes)
            || Text(element, "sha256") is not { Length: 64 } sha256 || !sha256.All(char.IsAsciiHexDigitLower))
        {
            return null;
        }

        return new SetupFile(name, url, size, sha256);
    }

    private static List<string>? ReadRevokes(JsonElement root)
    {
        if (!root.TryGetProperty("revokes", out var element))
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > 4)
        {
            return null;
        }

        var keys = new List<string>();
        foreach (var key in element.EnumerateArray())
        {
            if (key.ValueKind != JsonValueKind.String || key.GetString() is not { Length: > 0 and <= 64 } id)
            {
                return null;
            }

            keys.Add(id);
        }

        return keys;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static DateTimeOffset? Date(JsonElement element, string name) =>
        DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;

    private static bool IsLanguage(string tag) =>
        tag.Length is > 0 and <= 16 && tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n' || !char.IsControl(c))
            {
                plain.Append(c);
            }
        }

        return plain.ToString().Trim();
    }
}
