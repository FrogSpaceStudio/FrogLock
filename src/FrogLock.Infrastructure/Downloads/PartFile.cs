using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrogLock.Infrastructure.Downloads;

internal sealed record PartValidator(string? ETag, DateTimeOffset? LastModified, long? Total)
{
    [JsonIgnore]
    public RangeConditionHeaderValue? Condition =>
        Total is null ? null
        : ETag is not null ? new RangeConditionHeaderValue(EntityTagHeaderValue.Parse(ETag))
        : LastModified is { } date ? new RangeConditionHeaderValue(date)
        : null;

    public static PartValidator Of(HttpResponseHeaders headers, HttpContentHeaders content) =>
        new(headers.ETag is { IsWeak: false } tag ? tag.ToString() : null, content.LastModified, content.ContentLength);
}

internal sealed class PartFile(string directory, Guid jobId)
{
    public string Path { get; } = System.IO.Path.Join(directory, jobId.ToString("N") + ".part");

    private string ValidatorPath => System.IO.Path.ChangeExtension(Path, ".validator");

    public long Length => File.Exists(Path) ? new FileInfo(Path).Length : 0;

    public PartValidator? ReadValidator()
    {
        try
        {
            return File.Exists(ValidatorPath) ? JsonSerializer.Deserialize(File.ReadAllBytes(ValidatorPath), PartJsonContext.Default.PartValidator) : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return null;
        }
    }

    public void Begin(PartValidator validator)
    {
        Directory.CreateDirectory(directory);
        var temporary = ValidatorPath + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(validator, PartJsonContext.Default.PartValidator));
        File.Move(temporary, ValidatorPath, overwrite: true);
        using var _ = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.None);
    }

    public FileStream OpenAppend() =>
        new(Path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 0, FileOptions.Asynchronous);

    public void Delete()
    {
        File.Delete(Path);
        File.Delete(ValidatorPath);
        File.Delete(ValidatorPath + ".tmp");
    }
}

[JsonSerializable(typeof(PartValidator))]
internal sealed partial class PartJsonContext : JsonSerializerContext;
