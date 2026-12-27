using System.Text.Json.Serialization;

namespace FrogLock.Contracts.Ipc.V1;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SelfTestRequest), "selfTest")]
[JsonDerivedType(typeof(MemoryProbeRequest), "memoryProbe")]
[JsonDerivedType(typeof(InspectRequest), "inspect")]
[JsonDerivedType(typeof(ExtractRequest), "extract")]
[JsonDerivedType(typeof(IndexVpkRequest), "indexVpk")]
[JsonDerivedType(typeof(ReadManagerRequest), "readManager")]
[JsonDerivedType(typeof(MediaRequest), "media")]
[JsonDerivedType(typeof(SoundRequest), "sound")]
public abstract record WorkerRequest
{
    public required string Protocol { get; init; }
}

public sealed record SelfTestRequest : WorkerRequest
{
    public required string InputFile { get; init; }

    public required string OutputDirectory { get; init; }

    public required int LoopbackPort { get; init; }

    public required string PipeName { get; init; }

    public required IReadOnlyList<string> ProtectedDirectories { get; init; }

    public required IReadOnlyList<string> ProtectedFiles { get; init; }

    public required IReadOnlyList<string> ProtectedRegistryKeys { get; init; }
}

public sealed record MemoryProbeRequest : WorkerRequest
{
    public required long Bytes { get; init; }
}

public abstract record PackageRequest : WorkerRequest
{
    public required string InputFile { get; init; }

    public required string OutputDirectory { get; init; }

    public required JobLimits Limits { get; init; }
}

public sealed record InspectRequest : PackageRequest;

public sealed record ExtractRequest : PackageRequest;

public sealed record IndexVpkRequest : PackageRequest;
