using System.Security.Cryptography;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Installations;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed partial class ApplyWhenReady
{
    private readonly InstallationState _installations;
    private readonly RecoveryState _recovery;
    private readonly ApplyWaiting _waiting;
    private readonly AppState _state;
    private readonly ILogger<ApplyWhenReady> _logger;

    private readonly HashSet<(string Installation, string GameInfo)> _attempts = [];
    private bool _started;

    private bool _notStarting;
    private string? _installation;
    private bool _ready;

    private int _asking;

    private string? _restoring;

    private bool _queued;

    private string? _restored;

    public ApplyWhenReady(InstallationState installations, RecoveryState recovery, ApplyWaiting waiting, AppState state, ILogger<ApplyWhenReady> logger)
    {
        _installations = installations;
        _recovery = recovery;
        _waiting = waiting;
        _state = state;
        _logger = logger;
        state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.Snapshot))
            {
                FollowMounts();
            }
        };
        recovery.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecoveryState.IsChecking))
            {
                Changed?.Invoke();
            }
        };
    }

    public event Action? Changed;

    public bool IsRestoringMounts => _restoring is not null;

    public bool RestoredMounts => _restored is not null && _restored == _installations.InstallationId;

    public bool MayRestoreMounts => IsRestoringMounts || (!_started && !_notStarting) || RecoveryMayEnd || _asking > 0
        || ApplyChosen.IsImporting(_state.Snapshot.Unfinished) || (_started && (IsReady || WaitsForTheGame) && AttemptFor(_state.Snapshot) is not null);

    internal Task<bool?> Applying { get; private set; } = Task.FromResult<bool?>(false);

    private bool RecoveryMayEnd => _recovery.PausesApplyAndPlay && (_recovery.Status is not null || _recovery.IsChecking);

    private bool IsReady => _installations is { InstallationId: not null, Capabilities: { Apply.IsAvailable: true, Game: GameRunState.Closed } }
        && !_recovery.PausesApplyAndPlay;

    private bool WaitsForTheGame => _installations is { InstallationId: not null, Capabilities.Apply.Reason: CapabilityReason.GameRunning or CapabilityReason.SteamUpdating }
        && !_recovery.PausesApplyAndPlay;

    public void Start()
    {
        _started = true;
        _installations.PropertyChanged += (_, _) => Check();
        _recovery.PropertyChanged += (_, _) => Check();
        Check();
        Changed?.Invoke();
    }

    public void StartFailed()
    {
        _notStarting = true;
        Changed?.Invoke();
    }

    public void DismissRestored()
    {
        _restored = null;
        Changed?.Invoke();
    }

    private void Check()
    {
        var installation = _installations.InstallationId;
        var ready = IsReady;
        var became = ready && (!_ready || installation != _installation);
        (_installation, _ready) = (installation, ready);
        if (became)
        {
            Applying = AskAsync();
        }
    }

    private async Task<bool?> AskAsync()
    {
        _asking++;
        try
        {
            return await _waiting.ExecuteAsync();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotAskedLog(_logger, exception);
            return null;
        }
        finally
        {
            _asking--;
            Changed?.Invoke();
        }
    }

    private void FollowMounts()
    {
        var snapshot = _state.Snapshot;
        if (_restoring is { } installation)
        {
            if (!_queued || snapshot.IsDeploying)
            {
                return;
            }

            Finish(snapshot.Mounts?.Status == MountStatus.InPlace && snapshot.Plan?.InstallationId == installation);
        }

        if (_started && IsReady && AttemptFor(snapshot) is { } attempt)
        {
            _ = RestoreAsync(attempt);
        }
    }

    private (string Installation, string GameInfo)? AttemptFor(AppSnapshot snapshot)
    {
        if (snapshot is not { Mounts.Status: MountStatus.Lost, Retired: null, IsDeploying: false, Observed: { } observed, Plan: { Plan: { CanApply: true, IsEmpty: false } } plan }
            || plan.InstallationId != _installations.InstallationId || ApplyChosen.IsImporting(snapshot.Unfinished))
        {
            return null;
        }

        var attempt = (plan.InstallationId, Convert.ToHexString(SHA256.HashData(observed.GameInfo.Span)));
        return _attempts.Contains(attempt) ? null : attempt;
    }

    private async Task RestoreAsync((string Installation, string GameInfo) attempt)
    {
        _attempts.Add(attempt);
        (_restoring, _queued) = (attempt.Installation, false);
        Changed?.Invoke();
        if (Applying.IsCompleted)
        {
            Applying = AskAsync();
        }

        var queued = await Applying;
        if (queued is not true)
        {
            if (queued is false)
            {
                _attempts.Remove(attempt);
            }

            Finish(restored: false);
            return;
        }

        _state.Refresh();
        await _state.Refreshing;
        _queued = true;
        FollowMounts();
    }

    private void Finish(bool restored)
    {
        (_restoring, _restored) = (null, restored ? _restoring : null);
        Changed?.Invoke();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo pedir que se aplique lo pendiente")]
    private static partial void NotAskedLog(ILogger logger, Exception exception);
}
