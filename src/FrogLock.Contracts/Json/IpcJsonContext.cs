using System.Text.Json.Serialization;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.Contracts.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    MaxDepth = 64,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkerRequest))]
[JsonSerializable(typeof(WorkerResult))]
[JsonSerializable(typeof(SelfTestReport))]
[JsonSerializable(typeof(PackageReport))]
[JsonSerializable(typeof(VpkIndexReport))]
[JsonSerializable(typeof(ManagerReport))]
[JsonSerializable(typeof(ThumbnailRequest))]
[JsonSerializable(typeof(ThumbnailResult))]
[JsonSerializable(typeof(SoundResult))]
public sealed partial class IpcJsonContext : JsonSerializerContext;
