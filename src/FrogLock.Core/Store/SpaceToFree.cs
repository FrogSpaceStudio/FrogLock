using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Common;

namespace FrogLock.Core.Store;

public sealed record SpaceToFree(IReadOnlyList<Sha256> Artifacts)
{
    public string ToInput() => JsonSerializer.Serialize(new SpaceToFreeInput([.. Artifacts.Select(artifact => artifact.Hex)]), SpaceToFreeJson.Default.SpaceToFreeInput);

    public static SpaceToFree Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            var read = JsonSerializer.Deserialize(input, SpaceToFreeJson.Default.SpaceToFreeInput) ?? throw new FormatException("Lo que hay que liberar está vacío.");
            return new SpaceToFree([.. read.Artifacts.Select(Sha256.Parse)]);
        }
        catch (JsonException exception)
        {
            throw new FormatException("Lo que hay que liberar no se entiende.", exception);
        }
    }
}

internal sealed record SpaceToFreeInput(IReadOnlyList<string> Artifacts);

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SpaceToFreeInput))]
internal sealed partial class SpaceToFreeJson : JsonSerializerContext;
