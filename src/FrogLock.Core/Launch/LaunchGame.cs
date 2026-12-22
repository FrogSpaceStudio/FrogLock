using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Installations;

namespace FrogLock.Core.Launch;

public sealed class LaunchGame(
    IGameLauncher launcher,
    IDeploymentJournal journal,
    DetectDrift drift,
    DeploymentPlanner planner,
    ReapplyMounts mounts,
    IPendingRemountStore pending,
    TimeProvider time)
{
    internal static readonly TimeSpan ConfirmWithin = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(1);

    public async Task<LaunchOutcome> ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var withoutAddons = request.Mode == LaunchMode.WithoutManagedAddons;
        var capabilities = request.Capabilities;
        if (!capabilities.Launch.IsAvailable)
        {
            return new LaunchUnavailable(capabilities.Launch);
        }

        var unfinished = journal.Scan().Where(entry => entry.Status != JournalStatus.Closed).ToList();
        if (unfinished.Count > 0)
        {
            return new LaunchAwaitsRecovery(unfinished);
        }

        var report = drift.Execute(request.ReadBuild());
        if (!withoutAddons)
        {
            var warnings = Warnings(request, report);
            return warnings.Count > 0 && !request.Confirmed
                ? new LaunchNeedsConfirmation(warnings, null)
                : new LaunchAttempted(await LaunchAsync(request.ProbeGame, cancellationToken).ConfigureAwait(false), null);
        }

        var retire = planner.PlanMounts(report.Observed, mounted: false);
        if (!retire.IsEmpty && !capabilities.Apply.IsAvailable)
        {
            return new LaunchUnavailable(capabilities.Apply);
        }

        if (!request.Confirmed)
        {
            return new LaunchNeedsConfirmation([], retire);
        }

        DeploymentReceipt? retired = null;
        if (!retire.IsEmpty)
        {
            if (!retire.CanApply)
            {
                return new LaunchNotStarted(new DeploymentAborted(new PlanHasBlockers(retire.Blockers)));
            }

            var outcome = await RetireAsync(request, retire, report.Observed, cancellationToken).ConfigureAwait(false);
            if (outcome is not DeploymentConfirmed confirmed)
            {
                return new LaunchNotStarted(outcome);
            }

            retired = confirmed.Receipt;
        }

        return new LaunchAttempted(await LaunchAsync(request.ProbeGame, cancellationToken).ConfigureAwait(false), retired);
    }

    private List<LaunchWarning> Warnings(LaunchRequest request, DriftReport report)
    {
        var warnings = new List<LaunchWarning>();
        if (request.UnappliedChanges > 0)
        {
            warnings.Add(new LaunchWarning.UnappliedChanges(request.UnappliedChanges));
        }

        if (report.Drifted.Where(file => file.Drift == FileDrift.Missing).Select(file => file.Path).ToList() is { Count: > 0 } missing)
        {
            warnings.Add(new LaunchWarning.MissingFiles(missing));
        }

        if (pending.Read() is { } retired)
        {
            warnings.Add(new LaunchWarning.AddonsRetired(retired));
        }

        return warnings;
    }

    private async Task<DeploymentOutcome> RetireAsync(LaunchRequest request, DeploymentPlan retire, BaseState observed, CancellationToken cancellationToken)
    {
        var remount = planner.PlanRemount(observed, retire, request.OperationId);
        pending.Save(new PendingRemount(remount.PlanHash, LaunchMode.WithoutManagedAddons, request.OperationId, time.GetUtcNow()));
        DeploymentOutcome outcome;
        try
        {
            outcome = await mounts.ExecuteAsync(
                new MountApplication(
                    new DeploymentRequest(request.OperationId, request.InstallationId, retire, observed, request.ProbeGame, request.ReadBuild, request.GameClosedDeclared),
                    request.Capabilities.Apply),
                null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            pending.Clear();
            throw;
        }

        if (outcome is DeploymentAborted or DeploymentRolledBack)
        {
            pending.Clear();
        }

        return outcome;
    }

    private async Task<LaunchResult> LaunchAsync(Func<GameRunState> probeGame, CancellationToken cancellationToken)
    {
        try
        {
            launcher.Launch();
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return new LaunchResult.Failed(exception.Message);
        }

        var deadline = time.GetUtcNow() + ConfirmWithin;
        try
        {
            while (probeGame() is not (GameRunState.Starting or GameRunState.Running))
            {
                if (time.GetUtcNow() >= deadline)
                {
                    return new LaunchResult.Unconfirmed();
                }

                await Task.Delay(_poll, time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return new LaunchResult.Unconfirmed();
        }

        return new LaunchResult.Started();
    }
}

public sealed record LaunchRequest(
    LaunchMode Mode,
    Guid OperationId,
    string InstallationId,
    InstallationCapabilities Capabilities,
    int UnappliedChanges,
    bool Confirmed,
    Func<GameRunState> ProbeGame,
    Func<string> ReadBuild,
    bool GameClosedDeclared = false);

public abstract record LaunchOutcome;

public sealed record LaunchUnavailable(Capability Capability) : LaunchOutcome;

public sealed record LaunchAwaitsRecovery(IReadOnlyList<JournalEntry> Journals) : LaunchOutcome;

public sealed record LaunchNeedsConfirmation(IReadOnlyList<LaunchWarning> Warnings, DeploymentPlan? Retire) : LaunchOutcome;

public sealed record LaunchNotStarted(DeploymentOutcome Retire) : LaunchOutcome;

public sealed record LaunchAttempted(LaunchResult Result, DeploymentReceipt? Retired) : LaunchOutcome;

public abstract record LaunchResult
{
    public sealed record Started : LaunchResult;

    public sealed record Unconfirmed : LaunchResult;

    public sealed record Failed(string Detail) : LaunchResult;
}

public abstract record LaunchWarning
{
    public sealed record UnappliedChanges(int Count) : LaunchWarning;

    public sealed record MissingFiles(IReadOnlyList<string> Paths) : LaunchWarning;

    public sealed record AddonsRetired(PendingRemount Pending) : LaunchWarning;
}
