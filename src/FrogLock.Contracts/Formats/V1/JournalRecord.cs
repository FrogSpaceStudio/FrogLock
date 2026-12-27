using System.Text.Json.Serialization;

namespace FrogLock.Contracts.Formats.V1;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(JournalBegin), "begin")]
[JsonDerivedType(typeof(JournalRegistered), "registered")]
[JsonDerivedType(typeof(JournalAutoexecRegistered), "autoexecRegistered")]
[JsonDerivedType(typeof(JournalConVarsRegistered), "conVarsRegistered")]
[JsonDerivedType(typeof(JournalStepDone), "stepDone")]
[JsonDerivedType(typeof(JournalStopped), "stopped")]
[JsonDerivedType(typeof(JournalRecoveryStarted), "recoveryStarted")]
[JsonDerivedType(typeof(JournalClosed), "closed")]
public abstract record JournalRecord
{
    public const string CurrentSchema = "froglock-journal/1.0";
}

public sealed record JournalBegin : JournalRecord
{
    public required IReadOnlyList<string> Requires { get; init; }

    public required string OperationId { get; init; }

    public required string InstallationId { get; init; }

    public required string PlanHash { get; init; }

    public required string Build { get; init; }

    public required DateTimeOffset At { get; init; }
}

public sealed record JournalRegistered : JournalRecord
{
    public required IReadOnlyList<JournalStep> Steps { get; init; }

    public JournalGameInfo? GameInfo { get; init; }

    public required IReadOnlyList<ManifestFileEntry> Manifest { get; init; }

    public required bool GameClosedDeclared { get; init; }
}

public sealed record JournalStep
{
    public required string Kind { get; init; }

    public required JournalPath From { get; init; }

    public required JournalPath To { get; init; }

    public string? Sha256 { get; init; }

    public required long Size { get; init; }

    public JournalIdentity? Identity { get; init; }
}

public sealed record JournalPath
{
    public required string Area { get; init; }

    public required string Path { get; init; }
}

public sealed record JournalIdentity
{
    public required ulong Volume { get; init; }

    public required ulong FileId { get; init; }

    public required long Size { get; init; }

    public required DateTime LastWriteUtc { get; init; }
}

public sealed record JournalGameInfo
{
    public required string ExpectedSha256 { get; init; }

    public required string Sha256 { get; init; }
}

public sealed record JournalAutoexecRegistered : JournalRecord
{
    public string? ExpectedSha256 { get; init; }

    public required string Sha256 { get; init; }
}

public sealed record JournalConVarsRegistered : JournalRecord
{
    public required string ExpectedSha256 { get; init; }

    public required string Sha256 { get; init; }
}

public sealed record JournalStepDone : JournalRecord
{
    public required int Index { get; init; }
}

public sealed record JournalStopped : JournalRecord
{
    public required string Reason { get; init; }

    public required string Detail { get; init; }
}

public sealed record JournalRecoveryStarted : JournalRecord
{
    public required string Direction { get; init; }
}

public sealed record JournalClosed : JournalRecord
{
    public required string Outcome { get; init; }

    public required DateTimeOffset At { get; init; }
}
