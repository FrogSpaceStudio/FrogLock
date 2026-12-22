using System.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Launch;

public sealed class RemountWork(InstallationState installations, ProbeGameState probe, LaunchRequests requests)
{
    public const string GameClosed = "game-closed";

    public const string AppStarted = "app-started";

    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        RemountTrigger? trigger = requests.Take(operation.Input) ? LaunchRequests.ModeOf(operation.Input) switch
        {
            GameClosed => new RemountTrigger.GameClosed(),
            AppStarted => new RemountTrigger.AppStarted(),
            _ => null,
        } : null;
        if (trigger is null)
        {
            throw new FailureException(new Failure(FailureCode.RemountLost));
        }

        if (installations.Selected is not { } selected || installations.Ports is not { } ports)
        {
            throw new FailureException(new Failure(FailureCode.ApplyNoInstallation));
        }

        var outcome = await ports.Remount.ExecuteAsync(
            new RemountRequest(trigger, operation.Id, selected.Id.ToString(), installations.EvaluateNow().Apply,
                () => probe.Execute(selected.Installation), installations.ReadBuild),
            progress,
            cancellationToken).ConfigureAwait(false);
        if (trigger is RemountTrigger.AppStarted || outcome is RemountPending)
        {
            return;
        }

        if (FailureOf(outcome) is { } failure)
        {
            throw new FailureException(failure);
        }
    }

    internal static Failure? FailureOf(RemountOutcome outcome) => outcome switch
    {
        NoPendingRemount => null,
        RemountApplied applied => ApplyReviewedPlan.FailureOf(applied.Outcome) is { } cause ? new Failure(FailureCode.RemountNotConfirmed) { Cause = cause } : null,
        RemountUnavailable unavailable => new Failure(FailureCode.RemountUnavailable)
        {
            Number = (long)unavailable.Apply.Reason,
            Detail = unavailable.Apply.Detail,
            Cause = unavailable.Apply.Cause,
        },
        _ => new Failure(FailureCode.RemountReviewRequired),
    };
}

public sealed partial class RemountOnClose(InstallationState installations, OperationQueue queue, LaunchRequests requests, ILogger<RemountOnClose> logger)
{
    private string? _installation;
    private GameRunState? _last;

    internal Task Enqueuing { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        _installation = installations.InstallationId;
        _last = installations.Capabilities.Game;
        installations.PropertyChanged += OnChanged;
    }

    public void CheckNow()
    {
        if (installations.InstallationId is { } installationId && installations.Ports is { } ports)
        {
            Enqueuing = EnqueueAsync(installationId, ports, RemountWork.AppStarted);
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(InstallationState.Capabilities) or nameof(InstallationState.Selected)))
        {
            return;
        }

        var installationId = installations.InstallationId;
        var now = installations.Capabilities.Game;
        if (installationId != _installation)
        {
            _installation = installationId;
            _last = now;
            if (installationId is not null && installations.Ports is { } loaded)
            {
                Enqueuing = EnqueueAsync(installationId, loaded, RemountWork.AppStarted);
            }

            return;
        }

        var closed = _last is not (null or GameRunState.Closed) && now == GameRunState.Closed;
        _last = now;
        if (closed && installationId is not null && installations.Ports is { } ports)
        {
            Enqueuing = EnqueueAsync(installationId, ports, RemountWork.GameClosed);
        }
    }

    private async Task EnqueueAsync(string installationId, InstallationPorts ports, string mode)
    {
        try
        {
            if (await Task.Run(ports.Remounts.Read).ConfigureAwait(true) is null)
            {
                return;
            }

            await queue.EnqueueAsync(OperationKind.Remount, installationId, requests.Keep(mode), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            NotEnqueuedLog(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se encoló la reposición tras jugar sin addons")]
    private static partial void NotEnqueuedLog(ILogger logger, Exception exception);
}
