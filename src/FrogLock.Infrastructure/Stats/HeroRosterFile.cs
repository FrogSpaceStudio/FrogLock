using System.Text.Json;
using FrogLock.Core.Stats;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Stats;

internal sealed partial class HeroRosterFile(string directory, ILogger<HeroRosterFile> logger) : IHeroRosterStore
{
    public const string Name = "heroes.json";

    private const long Limit = 256 * 1024;
    private const int MaxHeroes = 200;
    private const int MaxName = 100;

    private readonly Lock _writing = new();

    private string FilePath => Path.Combine(directory, Name);

    public HeroRoster? Read()
    {
        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length > Limit)
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(file.FullName), new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("at", out var when) || when.ValueKind != JsonValueKind.String || !when.TryGetDateTimeOffset(out var at)
                || !root.TryGetProperty("heroes", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > MaxHeroes)
            {
                return null;
            }

            var heroes = rows.EnumerateArray().Select(Hero).OfType<HeroInfo>().ToList();
            return heroes.Count > 0 ? new HeroRoster(at, heroes) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Save(HeroRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("at", roster.At.UtcDateTime);
            writer.WriteStartArray("heroes");
            foreach (var hero in roster.Heroes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", hero.Id);
                writer.WriteString("name", hero.Name);
                writer.WriteString("head", hero.Head?.AbsoluteUri);
                writer.WriteString("portrait", hero.Portrait?.AbsoluteUri);
                writer.WriteString("backdrop", hero.Backdrop?.AbsoluteUri);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        try
        {
            lock (_writing)
            {
                Directory.CreateDirectory(directory);
                var temporary = FilePath + ".tmp";
                File.WriteAllBytes(temporary, buffer.ToArray());
                File.Move(temporary, FilePath, overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            NotSavedLog(logger, exception);
        }
    }

    private static HeroInfo? Hero(JsonElement row) =>
        row.ValueKind == JsonValueKind.Object
        && row.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var id)
        && Text(row, "name") is { Length: > 0 and <= MaxName } name
            ? new HeroInfo(id, name, Address(row, "head"), Address(row, "portrait"), Address(row, "backdrop"))
            : null;

    private static string? Text(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Uri? Address(JsonElement row, string key) =>
        Uri.TryCreate(Text(row, key), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "La lista de héroes no se pudo guardar")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);
}
