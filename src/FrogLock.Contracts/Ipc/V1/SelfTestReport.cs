namespace FrogLock.Contracts.Ipc.V1;

public sealed record SelfTestReport
{
    public required string InputSha256 { get; init; }

    public required IReadOnlyList<ProbeOutcome> Probes { get; init; }
}

public sealed record ProbeOutcome
{
    public required ProbeKind Kind { get; init; }

    public required string Target { get; init; }

    public required ProbeResult Result { get; init; }

    public required string Detail { get; init; }
}

public enum ProbeResult
{
    Denied,

    Escaped,

    Inconclusive,
}

public enum ProbeKind
{
    ConnectLoopback,
    ConnectPipe,
    ListDirectory,
    WriteOutsideOutput,
    WriteRegistry,
    CreateProcess,
}
