namespace FrogLock.Core.Inspection;

public sealed record IsolationEvidence
{
    public required string Mechanism { get; init; }

    public string? LaunchFailure { get; init; }

    public required bool LimitsVerified { get; init; }

    public required bool OutputAgreed { get; init; }

    public required bool InputDigestMatched { get; init; }

    public required IReadOnlyList<IsolationProbeResult> Probes { get; init; }

    public required MemoryProbeOutcome MemoryProbe { get; init; }

    public string Diagnostics { get; init; } = "";
}

public sealed record IsolationProbeResult(IsolationProbe Probe, string Target, IsolationProbeOutcome Outcome);

public enum IsolationProbeOutcome
{
    Denied,

    Escaped,

    Inconclusive,
}

public enum IsolationProbe
{
    ConnectLoopback,
    ConnectPipe,
    ListDirectory,
    WriteOutsideOutput,
    WriteRegistry,
    CreateProcess,
}

public enum MemoryProbeOutcome
{
    OtherFailure,
    ExitedNormally,
    KilledByOsMemoryLimit,
}
