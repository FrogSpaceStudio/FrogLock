using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Config;

public enum AutoexecSaving
{
    Idle,

    Waiting,

    Saving,

    Failed,
}

public sealed partial class AutoexecState : ObservableObject
{
    public static readonly TimeSpan SaveDelay = ConfigSaves.Delay;

    private readonly InstallationState _installations;
    private readonly RecoveryState _recovery;
    private readonly EditAutoexec _edit;
    private readonly AutoexecWork _work;
    private readonly IOperationLog _log;
    private readonly ILogger<AutoexecState> _logger;
    private readonly ConfigSaves _saves;
    private bool _allowed;
    private Failure? _notRead;

    public AutoexecState(InstallationState installations, RecoveryState recovery, EditAutoexec edit, AutoexecWork work, OperationQueue queue, IOperationLog log,
        TimeProvider time, ILogger<AutoexecState> logger)
    {
        _installations = installations;
        _recovery = recovery;
        _edit = edit;
        _work = work;
        _log = log;
        _logger = logger;
        _saves = new ConfigSaves(work, installations, queue, log, time, () => _installations.Capabilities.Config.IsAvailable,
            (operation, outcome) => Keep(operation.InstallationId == installations.InstallationId ? outcome?.KeptAt : null), ReadAsync, Show);
        _allowed = installations.Capabilities.Config.IsAvailable;
        installations.PropertyChanged += OnInstallationsChanged;
        recovery.PropertyChanged += OnRecoveryChanged;
        KeepRecovered();
        if (installations.Selected is not null)
        {
            Refreshing = RefreshAsync();
        }
    }

    [ObservableProperty]
    public partial AutoexecReading? Reading { get; private set; }

    [ObservableProperty]
    public partial AutoexecSaving Saving { get; private set; }

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsAnswering { get; private set; }

    public bool WaitsForGameToClose => Saving == AutoexecSaving.Saving && _installations.Capabilities.Game is not (null or GameRunState.Closed)
        && _log.Unfinished().FirstOrDefault(operation => operation.Kind.WritesGame && operation.InstallationId == _installations.InstallationId) is { } first
        && AppSnapshot.ChangesMods(first) && first.Kind != OperationKind.Launch;

    public bool IsUnread => _notRead is not null;

    [ObservableProperty]
    public partial string? KeptAt { get; private set; }

    internal Task Refreshing { get; private set; } = Task.CompletedTask;

    public void Start() => Refreshing = RefreshAsync();

    public async Task RefreshAsync()
    {
        await ReadAsync();
        if (Reading is { Block: AutoexecBlockState.Pending } or { IsNoted: false } && _notRead is null && !_saves.IsWaiting)
        {
            await _saves.SaveAsync(ConfigWork.Save);
        }
    }

    public Task EditAsync(AutoexecOrder order) => _saves.Track(EditCoreAsync(order));

    public async Task ResolveAsync(AutoexecResolution resolution)
    {
        _saves.StopWaiting();
        IsAnswering = resolution != AutoexecResolution.None;
        await _saves.SaveAsync(_work.InputOf(resolution));
    }

    public async Task RetryAsync()
    {
        await ReadAsync();
        if (_notRead is null)
        {
            await _saves.SaveAsync(ConfigWork.Save);
        }
    }

    public Task FlushAsync() => _saves.FlushAsync();

    private async Task EditCoreAsync(AutoexecOrder order)
    {
        if (_installations.Selected is not { } selected)
        {
            return;
        }

        var choices = await _edit.ExecuteAsync(selected.Id, order, CancellationToken.None);
        _saves.Changed();
        if (_installations.Selected != selected)
        {
            return;
        }

        Reading = Reading is null ? null : Reading with { Choices = choices };
        if (order is SetValue set && !choices.Any(choice => choice.IsOn && string.Equals(choice.Name, set.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _saves.SaveLater();
    }

    private async Task ReadAsync()
    {
        if (!await _saves.ReadAsync((ports, installation) => ports.Autoexec.Read.Execute(installation), Take))
        {
            Reading = null;
            _notRead = null;
            _saves.Forgive();
            Show();
        }
    }

    private void Take(AutoexecReading? reading, Exception? error)
    {
        if (error is not null)
        {
            NotReadLog(_logger, error);
        }

        _notRead = error is null ? null : Failure.Of(error);
        Reading = reading ?? Reading;
        if (reading is { Rejection: null, Block: AutoexecBlockState.InPlace or AutoexecBlockState.None })
        {
            _saves.Forgive();
        }

        Show();
    }

    private void Show()
    {
        var config = _installations.Capabilities.Config;
        Problem = _notRead is { } read ? FailureTexts.Of(new Failure(FailureCode.AutoexecUnreadable)) + " " + FailureTexts.Of(read)
            : _saves.NotSaved is { } saved ? FailureTexts.Of(saved)
            : Reading is { Rejection: null, Block: AutoexecBlockState.Pending } && !config.IsAvailable ? CapabilityTexts.Reason(config)
            : null;
        Saving = _saves.IsWaiting ? AutoexecSaving.Waiting
            : _saves.IsRunning ? AutoexecSaving.Saving
            : Problem is not null ? AutoexecSaving.Failed
            : AutoexecSaving.Idle;
        IsAnswering &= _saves.IsRunning;
    }

    private void Keep(string? paths)
    {
        if (paths is not null)
        {
            KeptAt = ConfigSaves.PathOf(paths);
            KeptLog(_logger, KeptAt);
        }
    }

    private void KeepRecovered()
    {
        if (_recovery.ConfigKeptAt is { } kept && Path.GetFileName(kept) == ConfigFile.Autoexec.Displaced.Path)
        {
            Keep(kept);
        }
    }

    private void OnInstallationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstallationState.Selected))
        {
            _saves.Forget();
            _notRead = null;
            Reading = null;
            KeptAt = null;
            _allowed = _installations.Capabilities.Config.IsAvailable;
            Refreshing = RefreshAsync();
        }
        else if (e.PropertyName == nameof(InstallationState.Capabilities) && _installations.Capabilities.Config.IsAvailable != _allowed)
        {
            _allowed = !_allowed;
            Refreshing = RefreshAsync();
        }
    }

    private void OnRecoveryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecoveryState.ConfigKeptAt))
        {
            KeepRecovered();
        }
        else if (e.PropertyName == nameof(RecoveryState.Status) && _saves.NotSaved?.Code == FailureCode.AutoexecUnfinishedOperation && !_recovery.PausesApplyAndPlay)
        {
            Refreshing = RefreshAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Otro programa cambió autoexec.cfg a la vez; su versión quedó en {Path}")]
    private static partial void KeptLog(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer autoexec.cfg")]
    private static partial void NotReadLog(ILogger logger, Exception exception);
}
