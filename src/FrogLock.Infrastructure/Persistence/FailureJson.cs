using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Common;

namespace FrogLock.Infrastructure.Persistence;

internal static class FailureJson
{
    public static string Write(Failure failure) => JsonSerializer.Serialize(failure, FailureJsonContext.Default.Failure);

    public static Failure Read(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (stored.StartsWith('{'))
        {
            try
            {
                if (JsonSerializer.Deserialize(stored, FailureJsonContext.Default.Failure) is { } failure)
                {
                    return failure;
                }
            }
            catch (JsonException)
            {
            }
        }

        return new Failure(FailureCode.Untranslated) { Detail = stored };
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, MaxDepth = 16, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(Failure))]
internal sealed partial class FailureJsonContext : JsonSerializerContext;
