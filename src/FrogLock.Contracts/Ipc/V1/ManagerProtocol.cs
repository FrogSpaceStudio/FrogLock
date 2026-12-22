namespace FrogLock.Contracts.Ipc.V1;

public enum ManagerFormat
{
    DeadlockModManager,
    Grimoire,
    Hideout,
}

public sealed record ReadManagerRequest : WorkerRequest
{
    public required ManagerFormat Format { get; init; }

    public required IReadOnlyList<ManagerInput> Inputs { get; init; }

    public required string GameRoot { get; init; }

    public required string OutputDirectory { get; init; }
}

public sealed record ManagerInput
{
    public required string Role { get; init; }

    public required string File { get; init; }
}

public static class ManagerRoles
{
    public const string State = "state";

    public const string Profiles = "profiles";

    public const string ManifestPrefix = "manifest:";
}

public static class ManagerLimits
{
    public const int MaxInputBytes = 32 << 20;

    public const int MaxInputs = 64;

    public const int MaxMods = 5_000;

    public const int MaxFilesPerMod = 100;

    public const int MaxPathsPerFile = 64;

    public const int MaxProfiles = 200;

    public const int MaxName = 200;

    public const int MaxPath = 240;
}

public sealed record ManagerReport
{
    public required ManagerVerdict Verdict { get; init; }

    public required IReadOnlyList<ManagerMod> Mods { get; init; }

    public required IReadOnlyList<ManagerProfile> Profiles { get; init; }
}

public enum ManagerVerdict
{
    Completed,

    NotUnderstood,

    TooMuch,
}

public enum ManagerSection
{
    Mod,
    Sound,
}

public sealed record ManagerMod
{
    public required string Key { get; init; }

    public string? Name { get; init; }

    public ManagerSection? Section { get; init; }

    public long? SubmissionId { get; init; }

    public long? FileId { get; init; }

    public required IReadOnlyList<ManagerFile> Files { get; init; }
}

public sealed record ManagerFile
{
    public required IReadOnlyList<string> Paths { get; init; }

    public string? Sha256 { get; init; }

    public long? Bytes { get; init; }
}

public sealed record ManagerProfile
{
    public required string Name { get; init; }

    public required bool Active { get; init; }

    public required IReadOnlyList<string> Mods { get; init; }
}
