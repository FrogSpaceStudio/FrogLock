using System.Security.Cryptography;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Installations;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed class ApplyWhenReady
{
    private readonly InstallationState _installations;
    private readonly RecoveryState _recovery;
    private readonly ApplyWaiting _waiting;
    private readonly AppState _state;

    private readonly HashSet<(string Installation, string GameInfo)> _attempts = [];
    private bool _started;

    private bool _notStarting;
    private string? _installation;
    private bool _ready;

    private int _asking;


    private bool _queued;


    public ApplyWhenReady(InstallationState installations, RecoveryState recovery, ApplyWaiting waiting, AppState state)
    {
        _installations = installations;
        _recovery = recovery;
        _waiting = waiting;
        _state = state;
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

    public bool IsRestoringMounts { get; private set; }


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
        finally
        {
            _asking--;
            Changed?.Invoke();
        }
    }

    private void FollowMounts()
    {
        var snapshot = _state.Snapshot;
        if (IsRestoringMounts)
        {
            if (!_queued || snapshot.IsDeploying)
            {
                return;
            }

            Finish();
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
        (IsRestoringMounts, _queued) = (true, false);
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

            Finish();
            return;
        }

        _state.Refresh();
        await _state.Refreshing;
        _queued = true;
        FollowMounts();
    }

    private void Finish()
    {
        IsRestoringMounts = false;
        Changed?.Invoke();
    }
}
