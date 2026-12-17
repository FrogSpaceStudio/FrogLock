using System.Text.Json.Serialization;
using FrogLock.Contracts.Formats.V1;

namespace FrogLock.Contracts.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    MaxDepth = 64)]
[JsonSerializable(typeof(ManifestFile))]
[JsonSerializable(typeof(JournalRecord))]
[JsonSerializable(typeof(PendingRemountFile))]
[JsonSerializable(typeof(BootstrapFile))]
public sealed partial class FormatsJsonContext : JsonSerializerContext;
