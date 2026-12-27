using System.ComponentModel;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Config;

public enum ConVarsSaving
{
    Idle,

    Waiting,

    WaitingForGame,

    Saving,

    Failed,

    TakenAway,
}

public sealed partial class ConVarsState : ObservableObject
{
    private readonly InstallationState _installations;
    private readonly RecoveryState _recovery;
    private readonly AppState _app;
    private readonly EditConVars _edit;
    private readonly EditPerformance _editPerformance;
    private readonly ConVarsWork _work;
    private readonly ILogger<ConVarsState> _logger;
    private readonly ConfigSaves _saves;

    private readonly HashSet<(string Installation, string Sha256)> _attempts = [];

    private readonly HashSet<string> _seenInPlace = [];

    private Task _ordering = Task.CompletedTask;
    private bool _ready;

    private bool _waitsForGame;
    private Failure? _notRead;
    private (string Installation, string Value)? _byHand;

    public ConVarsState(InstallationState installations, RecoveryState recovery, AppState app, EditConVars edit, EditPerformance editPerformance,
        ConVarsWork work, OperationQueue queue, IOperationLog log, TimeProvider time, ILogger<ConVarsState> logger)
    {
        _installations = installations;
        _recovery = recovery;
        _app = app;
        _edit = edit;
        _editPerformance = editPerformance;
        _work = work;
        _logger = logger;
        _saves = new ConfigSaves(work, installations, queue, log, time, () => IsReady, OnEnded, ReadAsync, Show);
        _ready = IsReady;
        installations.PropertyChanged += OnInstallationsChanged;
        recovery.PropertyChanged += OnRecoveryChanged;
        app.PropertyChanged += OnAppChanged;
        KeepRecovered();
        if (installations.Selected is not null)
        {
            Refreshing = RefreshAsync();
        }
    }

    [ObservableProperty]
    public partial ConVarsReading? Reading { get; private set; }

    [ObservableProperty]
    public partial ConVarsSaving Saving { get; private set; }

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial bool CanAnswer { get; private set; }

    [ObservableProperty]
    public partial string? CannotAnswer { get; private set; }

    [ObservableProperty]
    public partial bool IsAnswering { get; private set; }

    [ObservableProperty]
    public partial string? KeptAt { get; private set; }

    public string? LastByHand => _byHand is { } seen && seen.Installation == _installations.InstallationId ? seen.Value : null;

    public bool IsUnread => _notRead is not null || Reading?.Rejection is not null;

    internal Task Refreshing { get; private set; } = Task.CompletedTask;

    private bool IsReady => !_waitsForGame && _installations is { InstallationId: not null, Capabilities: { Config.IsAvailable: true, Game: GameRunState.Closed } }
        && !_recovery.PausesApplyAndPlay;

    private bool RecoveryWaitsForGame => _recovery.Status is RecoveryUnavailable { Obstacle: RecoveryObstacle.GameNotClosed };

    public void Start() => Refreshing = RefreshAsync();

    public async Task RefreshAsync()
    {
        await ReadAsync();
        if (_saves.IsRunning)
        {
            _ready = false;
            return;
        }

        if (!IsReady || _notRead is not null || _saves.IsWaiting || Reading is not { IsPending: true } || AttemptOf(Reading) is not { } attempt || !_attempts.Add(attempt))
        {
            return;
        }

        if (!await _saves.SaveAsync(ConfigWork.Save))
        {
            _attempts.Remove(attempt);
            Show();
        }
    }

    public Task<FieldOfViewProblem?> EditAsync(FieldOfViewOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var seen = Reading?.LineToReplace;
        return InTurn((selected, ports) => EditCoreAsync(selected, ports, order, seen));
    }

    public Task<PerformanceProblem?> EditAsync(params IReadOnlyList<SettingOrder> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
        return InTurn((selected, ports) => EditSettingsAsync(selected, ports, orders));
    }

    public Task<PerformanceProblem?> ApplyConfigAsync(string id) => InTurn((selected, ports) => OrderAsync(selected, ports, new ApplyConfig(id)));

    public Task<PerformanceProblem?> RemoveConfigAsync() => InTurn((selected, ports) => OrderAsync(selected, ports, new RemoveConfig()));

    public Task<PerformanceProblem?> TurnValuesAsync(IReadOnlyList<string> names, bool isOn) =>
        InTurn((selected, ports) => OrderAsync(selected, ports, new TurnConfigValues(names, isOn)));

    public async Task ResolveAsync(ConVarsResolution resolution)
    {
        _saves.StopWaiting();
        IsAnswering = resolution != ConVarsResolution.None;
        await _saves.SaveAsync(_work.InputOf(resolution));
    }

    public async Task RetryAsync()
    {
        await _installations.EvaluateAsync(CancellationToken.None);
        _saves.Forgive();
        ForgetAttempts(_installations.InstallationId);
        await RefreshAsync();
    }

    public async Task FlushAsync()
    {
        await _saves.FlushAsync();
        if (!_saves.IsRunning)
        {
            ForgetAttempts(_installations.InstallationId);
            await RefreshAsync();
        }
    }

    private Task<T?> InTurn<T>(Func<SelectedInstallation, InstallationPorts?, Task<T?>> order)
        where T : struct
    {
        if (_installations.Selected is not { } selected)
        {
            return Task.FromResult<T?>(null);
        }

        var ports = _installations.Ports;
        var ordered = RunAsync(_ordering);
        _ordering = ordered;
        return _saves.Track(ordered);

        async Task<T?> RunAsync(Task previous)
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            return await order(selected, ports);
        }
    }

    private async Task<FieldOfViewProblem?> EditCoreAsync(SelectedInstallation selected, InstallationPorts? ports, FieldOfViewOrder order, string? seen)
    {
        if (order.Value is { } value && !FieldOfView.TryRead(value, out _, out var problem))
        {
            return problem;
        }

        var reading = IsSelected(selected) ? Reading : null;
        if (reading is null || (order.IsOn is null && reading.FieldOfView is null))
        {
            reading = await ReadForAsync(selected, ports);
        }

        if (order.IsOn is null && reading?.FieldOfView is null)
        {
            order = InGame(reading) is null ? order with { OnlyIfChosen = reading is null } : order with { IsOn = true };
        }

        if (IsSetElsewhere() || seen is not null)
        {
            reading = await ReadForAsync(selected, ports) ?? reading;
            if (IsSetElsewhere())
            {
                return FieldOfViewProblem.SetElsewhere;
            }
        }

        await AdoptSettingsAsync(selected, reading);
        var line = reading?.LineToReplace is null ? null : seen;
        if (await _edit.ExecuteAsync(selected.Id, order with { ByHand = line }, CancellationToken.None) is not { } choice || !Chose(selected))
        {
            return null;
        }

        Reading = Reading is null ? null : Reading with { FieldOfView = choice };
        if (line is not null)
        {
            if (choice.Replaces is not null && !IsUnread)
            {
                _saves.SaveLater();
            }

            await RefreshAsync();
            return null;
        }

        if ((choice.IsOn || order.IsOn is not null) && !IsUnread)
        {
            _saves.SaveLater();
        }
        else
        {
            await RefreshAsync();
        }

        return null;

        bool IsSetElsewhere() => reading is { IsSetElsewhere: true } && (seen is null || !reading.CanReplaceByHand) && (order.IsOn ?? reading.FieldOfView?.IsOn) == true;
    }

    private async Task<PerformanceProblem?> EditSettingsAsync(SelectedInstallation selected, InstallationPorts? ports, IReadOnlyList<SettingOrder> orders)
    {
        var reading = await ReadForAsync(selected, ports) ?? (IsSelected(selected) ? Reading : null);
        var chosen = orders.Where(order => order.Value is not null).ToList();
        if (chosen.Count > 0)
        {
            if (reading is not { Rejection: null })
            {
                return null;
            }

            if (reading.OtherManagers.Count > 0 || chosen.Exists(order => reading.LineOf(order.Name) is not null))
            {
                return PerformanceProblem.SetElsewhere;
            }
        }

        await AdoptAsync(selected, reading);
        await _edit.ExecuteAsync(selected.Id, orders, CancellationToken.None);
        await SaveChosenAsync(selected);
        return null;
    }

    private async Task<PerformanceProblem?> OrderAsync(SelectedInstallation selected, InstallationPorts? ports, PerformanceOrder order)
    {
        ConVarsReading? reading = null;
        if (order is ApplyConfig or TurnConfigValues { IsOn: true })
        {
            reading = await ReadForAsync(selected, ports) ?? (IsSelected(selected) ? Reading : null);
            if (reading is not { Rejection: null })
            {
                return null;
            }

            if (reading.OtherManagers.Count > 0)
            {
                return PerformanceProblem.SetElsewhere;
            }
        }

        if (order is ApplyConfig)
        {
            await AdoptAsync(selected, reading);
        }

        await _editPerformance.ExecuteAsync(selected.Id, order, CancellationToken.None);
        await SaveChosenAsync(selected);
        return null;
    }

    private async Task AdoptAsync(SelectedInstallation selected, ConVarsReading? reading)
    {
        if (reading is { FieldOfView: null, UnknownFieldOfView: { } theirs } && FieldOfView.TryRead(theirs, out var fieldOfView, out _))
        {
            await _edit.ExecuteAsync(selected.Id, new FieldOfViewOrder(IsOn: true, fieldOfView), CancellationToken.None);
        }

        await AdoptSettingsAsync(selected, reading);
    }

    private async Task AdoptSettingsAsync(SelectedInstallation selected, ConVarsReading? reading)
    {
        if (reading is { UnknownSettings: { Count: > 0 } unknown })
        {
            await _edit.ExecuteAsync(selected.Id, [.. unknown.Select(choice => new SettingOrder(choice.Name, choice.Value))], CancellationToken.None);
        }
    }

    private async Task SaveChosenAsync(SelectedInstallation selected)
    {
        if (!Chose(selected))
        {
            return;
        }

        if (!IsUnread)
        {
            _saves.SaveLater();
        }

        await RefreshAsync();
    }

    private bool IsSelected(SelectedInstallation installation) => _installations.Selected?.Id == installation.Id;

    private async Task<ConVarsReading?> ReadForAsync(SelectedInstallation selected, InstallationPorts? ports)
    {
        if (IsSelected(selected))
        {
            await ReadAsync();
            if (IsSelected(selected))
            {
                return IsUnread ? null : Reading;
            }
        }

        try
        {
            return ports is null ? null : await Task.Run(() => ports.ConVars.Read.Execute(selected.Id)) is { Rejection: null } reading ? reading : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            NotReadLog(_logger, exception);
            return null;
        }
    }

    private static string? InGame(ConVarsReading? reading) => reading switch
    {
        { FieldOfView: null, Adoptable: { IsOn: true } theirs } => theirs.Value,
        { FieldOfView: null } => reading.UnknownFieldOfView,
        _ => null,
    };

    private bool Chose(SelectedInstallation selected)
    {
        _saves.Changed();
        ForgetAttempts(selected.Id.ToString());
        _seenInPlace.Remove(selected.Id.ToString());
        return IsSelected(selected);
    }

    private async Task ReadAsync()
    {
        if (!await _saves.ReadAsync((ports, installation) => ports.ConVars.Read.Execute(installation), Take))
        {
            Reading = null;
            _notRead = null;
            _saves.Forgive();
            Show();
        }
    }

    private void Take(ConVarsReading? reading, Exception? error)
    {
        if (error is not null)
        {
            NotReadLog(_logger, error);
        }

        _notRead = error is null ? null : Failure.Of(error);
        var installation = _installations.InstallationId;
        if (installation is not null && reading?.ByHand is { Owner: ConVarsOwner.File, Value: { } typed }
            && FieldOfView.TryRead(typed, out var value, out _))
        {
            _byHand = (installation, value);
        }

        Reading = reading ?? Reading;
        if (reading is { Rejection: null, IsPending: false, Block: not ConVarsBlockState.Edited })
        {
            _saves.Forgive();
        }

        if (reading is { Rejection: null, Block: ConVarsBlockState.InPlace or ConVarsBlockState.None }
            && installation is not null && _seenInPlace.Add(installation))
        {
            ForgetAttempts(installation);
        }

        Show();
    }

    private void OnEnded(Operation operation, ConfigOutcome? outcome)
    {
        var waitsForGame = outcome is ConVarsWaitsForGame;
        var untried = waitsForGame || (outcome is null && operation.State == OperationState.Succeeded);
        if (untried)
        {
            ForgetAttempts(operation.InstallationId);
        }

        if (operation.InstallationId != _installations.InstallationId)
        {
            return;
        }

        Keep(outcome?.KeptAt);
        _waitsForGame |= waitsForGame;
        _ready &= !untried;
    }

    private void Check()
    {
        var ready = IsReady;
        var became = ready && !_ready;
        _ready = ready;
        if (!became)
        {
            Show();
            return;
        }

        if (_saves.NotSaved?.Code is FailureCode.ConVarsUnfinishedOperation or FailureCode.ConVarsNotAllowed)
        {
            ForgetAttempts(_installations.InstallationId);
        }

        Refreshing = RefreshAsync();
    }

    private void Show()
    {
        var capabilities = _installations.Capabilities;
        var isPending = Reading is { IsPending: true };
        Problem = _notRead is { } read ? Localized.Format(Strings.Config_ConVarsNotRead, FailureTexts.Of(read))
            : Reading?.Rejection is { } rejection ? FailureTexts.Of(new Failure(FailureCode.ConVarsUnreadable) { Number = (long)rejection })
            : _saves.NotSaved is { } saved ? FailureTexts.Of(saved)
            : isPending && !capabilities.Config.IsAvailable ? CapabilityTexts.Reason(capabilities.Config)
            : isPending && _recovery.IsPending && !RecoveryWaitsForGame ? FailureTexts.Of(new Failure(FailureCode.ConVarsUnfinishedOperation))
            : null;
        var waitsForGame = _waitsForGame || RecoveryWaitsForGame || capabilities.Game != GameRunState.Closed;
        Saving = _saves.IsWaiting ? ConVarsSaving.Waiting
            : _saves.IsRunning ? ConVarsSaving.Saving
            : Problem is not null ? ConVarsSaving.Failed
            : !isPending ? ConVarsSaving.Idle
            : AttemptOf(Reading!) is { } attempt && _attempts.Contains(attempt) ? ConVarsSaving.TakenAway
            : waitsForGame ? ConVarsSaving.WaitingForGame
            : ConVarsSaving.Waiting;
        CanAnswer = Reading is { Block: ConVarsBlockState.Edited } && IsReady && !_saves.IsRunning && !_saves.IsWaiting;
        CannotAnswer = Reading is not { Block: ConVarsBlockState.Edited } ? null
            : waitsForGame ? Strings.Config_AnswerLater
            : capabilities.Config.IsAvailable && _recovery.PausesApplyAndPlay ? FailureTexts.Of(new Failure(FailureCode.ConVarsUnfinishedOperation))
            : null;
        IsAnswering &= _saves.IsRunning;
    }

    private (string Installation, string Sha256)? AttemptOf(ConVarsReading reading) =>
        _installations.InstallationId is { } installation && reading.Sha256 is { } sha256 ? (installation, sha256) : null;

    private void ForgetAttempts(string? installation) => _attempts.RemoveWhere(attempt => attempt.Installation == installation);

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
        if (_recovery.ConfigKeptAt is { } kept && Path.GetFileName(kept) == ConfigFile.GameInfo.Displaced.Path)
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
            _waitsForGame = false;
            Reading = null;
            KeptAt = null;
            _ready = IsReady;
            Refreshing = RefreshAsync();
        }
        else if (e.PropertyName == nameof(InstallationState.Capabilities))
        {
            _waitsForGame = false;
            Check();
        }
    }

    private void OnRecoveryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecoveryState.ConfigKeptAt))
        {
            KeepRecovered();
        }
        else if (e.PropertyName == nameof(RecoveryState.Status))
        {
            _ready &= _saves.NotSaved?.Code != FailureCode.ConVarsUnfinishedOperation;
            Check();
        }
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot) && _app.Snapshot is { IsDeploying: false, Observed: { } observed }
            && (_notRead is not null || Convert.ToHexStringLower(SHA256.HashData(observed.GameInfo.Span)) != Reading?.Sha256))
        {
            Refreshing = RefreshAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Otro programa cambió gameinfo.gi a la vez; su versión quedó en {Path}")]
    private static partial void KeptLog(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer gameinfo.gi")]
    private static partial void NotReadLog(ILogger logger, Exception exception);
}
