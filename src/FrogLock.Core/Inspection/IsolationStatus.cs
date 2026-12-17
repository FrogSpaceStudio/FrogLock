using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed record IsolationStatus
{
    private IsolationStatus(string mechanism, DateTimeOffset checkedAt, IsolationCheck? failedCheck, string reason)
    {
        Mechanism = mechanism;
        CheckedAt = checkedAt;
        FailedCheck = failedCheck;
        Reason = reason;
    }

    public string Mechanism { get; }

    public DateTimeOffset CheckedAt { get; }

    public IsolationCheck? FailedCheck { get; }

    public string Reason { get; }

    public IsolationAvailability Availability =>
        FailedCheck is null ? IsolationAvailability.Available : IsolationAvailability.Unavailable;

    public static IsolationStatus Evaluate(IsolationEvidence evidence, DateTimeOffset checkedAt)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var (check, reason) = FirstFailure(evidence);
        return new IsolationStatus(evidence.Mechanism, checkedAt, check, reason);
    }

    public static Capability CapabilityOf(IsolationStatus? status, DateTimeOffset now) => status switch
    {
        null => new Capability(CapabilityKey, CapabilityState.PendingValidation, CapabilityReason.IsolationUnchecked, "sin autotest", now),
        { Availability: IsolationAvailability.Available } =>
            new Capability(CapabilityKey, CapabilityState.Available, CapabilityReason.None, status.Mechanism, status.CheckedAt),
        _ => new Capability(CapabilityKey, CapabilityState.TemporarilyBlocked, CapabilityReason.IsolationFailed,
            $"{status.Mechanism}: {status.FailedCheck} {status.Reason}", status.CheckedAt),
    };

    public const string CapabilityKey = "inspection.isolation";

    public static IsolationStatus Restore(string mechanism, DateTimeOffset checkedAt, IsolationCheck? failedCheck, string reason) =>
        new(mechanism, checkedAt, failedCheck, reason);

    private static (IsolationCheck? Check, string Reason) FirstFailure(IsolationEvidence evidence)
    {
        if (evidence.LaunchFailure is { } launchFailure)
        {
            return (IsolationCheck.WorkerLaunched, launchFailure);
        }

        if (!evidence.LimitsVerified)
        {
            return (IsolationCheck.LimitsVerified, evidence.Diagnostics);
        }

        if (!evidence.OutputAgreed)
        {
            return (IsolationCheck.OutputAgreed, evidence.Diagnostics);
        }

        if (!evidence.InputDigestMatched)
        {
            return (IsolationCheck.InputRead, evidence.Diagnostics);
        }

        var missing = Enum.GetValues<IsolationProbe>().Where(probe => evidence.Probes.All(result => result.Probe != probe)).ToList();
        if (missing.Count > 0)
        {
            return (IsolationCheck.ProbesAttempted, string.Join(", ", missing));
        }

        if (evidence.Probes.FirstOrDefault(result => result.Outcome == IsolationProbeOutcome.Escaped) is { } escaped)
        {
            return (IsolationCheck.ProbesBlocked, $"{escaped.Probe} {escaped.Target}");
        }

        if (evidence.Probes.FirstOrDefault(result => result.Outcome != IsolationProbeOutcome.Denied) is { } inconclusive)
        {
            return (IsolationCheck.ProbesDenied, $"{inconclusive.Probe} {inconclusive.Target}. {evidence.Diagnostics}");
        }

        if (evidence.MemoryProbe != MemoryProbeOutcome.KilledByOsMemoryLimit)
        {
            return (IsolationCheck.MemoryLimitEnforced, $"{evidence.MemoryProbe}. {evidence.Diagnostics}");
        }

        return (null, "");
    }
}

public enum IsolationAvailability
{
    Unavailable,
    Available,
}

public enum IsolationCheck
{
    WorkerLaunched,
    LimitsVerified,
    OutputAgreed,
    InputRead,
    ProbesAttempted,
    ProbesBlocked,

    ProbesDenied,
    MemoryLimitEnforced,
}
