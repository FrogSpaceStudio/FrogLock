using System.Diagnostics.CodeAnalysis;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Localization;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Vive lo que la app; el semáforo no tiene espera pendiente al cerrar.")]
public sealed partial class RecoveryState : ObservableObject
{
    private readonly InstallationState _installations;
    private readonly ProbeGameState _probe;
    private readonly IOperationLog _log;
    private readonly ILogger<RecoveryState> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _checks;

    private GameRunState? _checkedWith;

    public RecoveryState(InstallationState installations, ProbeGameState probe, IOperationLog log, OperationQueue queue, ILogger<RecoveryState> logger)
    {
        _installations = installations;
        _probe = probe;
        _log = log;
        _logger = logger;
        installations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstallationState.Selected))
            {
                Status = null;
                Checking = CheckAsync(CancellationToken.None);
            }
            else if (e.PropertyName == nameof(InstallationState.Capabilities) && MayGoOn)
            {
                Checking = CheckAsync(CancellationToken.None);
            }
        };
        if (installations.Selected is not null)
        {
            Checking = CheckAsync(CancellationToken.None);
        }

        queue.Changed += operation =>
        {
            if (operation.Kind.WritesGame && operation.State is not (OperationState.Queued or OperationState.Running))
            {
                Dispatcher.UIThread.Post(() => Checking = CheckAsync(CancellationToken.None));
            }
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PausesApplyAndPlay), nameof(PauseReason), nameof(IsPending))]
    public partial RecoveryStatus? Status { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty]
    public partial string? Result { get; private set; }

    [ObservableProperty]
    public partial string? ConfigKeptAt { get; private set; }

    public bool AwaitsConfigPermission { get; private set; }

    public bool IsPending => Status is { PausesApplyAndPlay: true };

    public bool PausesApplyAndPlay => _installations.Selected is not null && (Status is null || Status.PausesApplyAndPlay);

    public string? PauseReason => !PausesApplyAndPlay ? null
        : Status is null ? Strings.Shell_CheckingWhetherAnOperationWas
        : Strings.Shell_AnOperationWasLeftHalffinished;

    private bool MayGoOn => Status is RecoveryUnavailable { Obstacle: RecoveryObstacle.GameNotClosed } && !IsChecking
        && _installations.Capabilities.Game is { } game && (game == GameRunState.Closed || game != _checkedWith);

    internal Task Checking { get; private set; } = Task.CompletedTask;

    public Task CheckAsync(CancellationToken cancellationToken) => RunAsync(null, gameClosedDeclared: false, cancellationToken);

    public async Task RunAsync(RecoveryDirection? choice, bool gameClosedDeclared, CancellationToken cancellationToken)
    {
        IsChecking = ++_checks > 0;
        try
        {
            await _gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            IsChecking = --_checks > 0;
            throw;
        }

        try
        {
            _checkedWith = _installations.Capabilities.Game;
            if (_installations.Selected is not { } selected || _installations.Ports is not { } ports || IsDeploying(selected))
            {
                return;
            }

            if (choice is null && await Task.Run(() => NeverWritten(ports), cancellationToken))
            {
                Show(new NothingPending(null));
                return;
            }

            var config = await Task.Run(() => RecoverConfigAsync(ports, cancellationToken), cancellationToken);

            if (WritesBlocked)
            {
                Show(await Task.Run(() => Explained(LookWithoutLock(ports), ports, config), cancellationToken));
                return;
            }

            var request = Request(selected, choice, gameClosedDeclared);
            Show(await Task.Run(async () => Explained(await ports.Recover.ExecuteAsync(request, cancellationToken), ports, config), cancellationToken));
        }
        finally
        {
            _gate.Release();
            IsChecking = --_checks > 0;
        }
    }

    private bool WritesBlocked =>
        _installations.Capabilities.Apply.Reason is CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown;

    private bool ConfigWritesBlocked =>
        _installations.Capabilities.Config.Reason is CapabilityReason.ConfigPending or CapabilityReason.SteamLibrariesUnknown;

    private async Task<RecoveryUnavailable?> RecoverConfigAsync(InstallationPorts ports, CancellationToken cancellationToken)
    {
        if (ConfigWritesBlocked)
        {
            return null;
        }

        try
        {
            if (!(WritesBlocked ? ports.Journal.Scan().Any(entry => entry.Status == JournalStatus.Open) : HasOpenConfig(ports)))
            {
                return null;
            }

            var recovery = await ports.RecoverConfig.ExecuteAsync(cancellationToken);
            if (recovery.KeptAt is { } kept)
            {
                Dispatcher.UIThread.Post(() => ConfigKeptAt = kept);
            }

            return recovery.WaitsForGame ? new RecoveryUnavailable(RecoveryObstacle.GameNotClosed, ports.Tree.ManagedRoot) : null;
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            ConfigNotRecoveredLog(_logger, exception);
            return new RecoveryUnavailable(RecoveryObstacle.Failed, ports.Tree.ManagedRoot) { Cause = Failure.Of(exception) };
        }
    }

    private RecoveryStatus Explained(RecoveryStatus status, InstallationPorts ports, RecoveryUnavailable? config)
    {
        var isConfig = status is RecoveryUnavailable { Obstacle: RecoveryObstacle.WritesBlocked } && HasOpenConfig(ports);
        AwaitsConfigPermission = isConfig && ConfigWritesBlocked;
        return !isConfig || AwaitsConfigPermission ? status
            : config ?? new RecoveryUnavailable(RecoveryObstacle.InstallationBusy, ports.Tree.ManagedRoot);
    }

    private static bool HasOpenConfig(InstallationPorts ports) =>
        ports.Journal.Scan().Any(entry => entry is { Status: JournalStatus.Open, OperationId: { } operation }
            && ports.Journal.Read(operation).OfType<ConfigFileRegistered>().Any());

    private static RecoveryStatus LookWithoutLock(InstallationPorts ports) =>
        ports.Journal.Scan().Any(entry => entry.Status != JournalStatus.Closed)
            ? new RecoveryUnavailable(RecoveryObstacle.WritesBlocked, ports.Tree.ManagedRoot)
            : new NothingPending(null);

    public async Task ReconcileAsync(Guid operation, IReadOnlyList<StepPath> setAside, bool gameClosedDeclared, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_installations.Selected is not { } selected || _installations.Ports is not { } ports)
            {
                return;
            }

            if (WritesBlocked)
            {
                Show(await Task.Run(() => LookWithoutLock(ports), cancellationToken));
                return;
            }

            var request = Request(selected, null, gameClosedDeclared);
            var reconciled = await Task.Run(() => ports.Reconcile.Execute(operation, setAside, request), cancellationToken);
            Show(reconciled is RecoveryNeeded or NothingPending
                ? await Task.Run(() => ports.Recover.ExecuteAsync(request, cancellationToken), cancellationToken)
                : reconciled);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void DismissResult() => Result = null;

    private static bool NeverWritten(InstallationPorts ports) => ports.Journal.Scan().Count == 0 && ports.Tree.ReadManifest() is null;

    private bool IsDeploying(SelectedInstallation selected) =>
        _log.Unfinished().Any(operation => operation.Kind.WritesGame && operation.InstallationId == selected.Id.ToString());

    private RecoveryRequest Request(SelectedInstallation selected, RecoveryDirection? choice, bool gameClosedDeclared) =>
        new(() => _probe.Execute(selected.Installation), _installations.ReadBuild, choice, gameClosedDeclared);

    private void Show(RecoveryStatus status)
    {
        Status = status;
        if (status is NothingPending { Resolved: { } resolved })
        {
            Result = ResultOf(resolved);
        }

        RecoveryLog(_logger, status.GetType().Name, status.PausesApplyAndPlay);
    }

    internal static string ResultOf(DeploymentOutcome resolved) => resolved switch
    {
        DeploymentAborted =>
            Strings.Shell_FrogLockClosedWhilePreparingChanges,
        DeploymentRolledBack { Missing.Count: > 0 } rolledBack =>
            Localized.Format(Strings.Shell_TheOperationWasUndoneThe, rolledBack.Missing.Count),
        DeploymentRolledBack =>
            Strings.Shell_TheOperationWasUndoneTheGame,
        DeploymentCompleted =>
            Strings.Shell_TheHalffinishedOperationWasCompleted,
        _ => Strings.Shell_TheHalffinishedOperationWasClosed,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo cerrar la operación a medias de Config")]
    private static partial void ConfigNotRecoveredLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recuperación: {Status}; Aplicar y Jugar en pausa: {Paused}")]
    private static partial void RecoveryLog(ILogger logger, string status, bool paused);
}
