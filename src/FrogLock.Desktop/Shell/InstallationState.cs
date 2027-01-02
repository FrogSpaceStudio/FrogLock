using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Core.Migration;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Localization;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

public sealed record InstallationPorts(IManagedTree Tree, IDeploymentJournal Journal, ApplyProfile Apply, RecoverInterruptedOperation Recover, Reconcile Reconcile)
{
    public required MoveForeignFilesOut MoveOut { get; init; }

    public required RemoveOriginals RemoveOriginals { get; init; }

    public required RecycleOtherMods RecycleOtherMods { get; init; }

    public required LaunchGame Launch { get; init; }

    public required CompleteRemount Remount { get; init; }

    public required IPendingRemountStore Remounts { get; init; }

    public required AutoexecPorts Autoexec { get; init; }

    public required ConVarsPorts ConVars { get; init; }

    public required RecoverConfigFiles RecoverConfig { get; init; }
}

public sealed record AutoexecPorts(ReadAutoexec Read, SaveAutoexec Save);

public sealed record ConVarsPorts(ReadConVars Read, SaveConVars Save);

public sealed partial class InstallationState : ObservableObject
{
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan LocateInterval = TimeSpan.FromSeconds(30);

    private readonly IInstallationStore _store;
    private readonly DetectInstallations _detect;
    private readonly SelectInstallation _select;
    private readonly CreateInitialProfile _createProfile;
    private readonly EvaluateCapabilities _evaluate;
    private readonly DecideRealInstallationWrites _decideWrites;
    private readonly DecideConfigWrites _decideConfigWrites;
    private readonly IGameFolderProbe _folders;
    private readonly Func<GameInstallation, InstallationPorts> _ports;
    private readonly TimeProvider _time;
    private readonly ILogger<InstallationState> _logger;
    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset _locateAgain;

    public InstallationState(IInstallationStore store, DetectInstallations detect, SelectInstallation select, CreateInitialProfile createProfile, EvaluateCapabilities evaluate,
        DecideRealInstallationWrites decideWrites, DecideConfigWrites decideConfigWrites, IGameFolderProbe folders, Func<GameInstallation, InstallationPorts> ports, TimeProvider time,
        ILogger<InstallationState> logger)
    {
        _store = store;
        _detect = detect;
        _select = select;
        _createProfile = createProfile;
        _evaluate = evaluate;
        _decideWrites = decideWrites;
        _decideConfigWrites = decideConfigWrites;
        _folders = folders;
        _ports = ports;
        _time = time;
        _logger = logger;
        Capabilities = evaluate.Execute(null);
    }

    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    public Task Loaded => _loaded.Task;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallationId))]
    public partial SelectedInstallation? Selected { get; private set; }

    [ObservableProperty]
    public partial InstallationCapabilities Capabilities { get; private set; }

    [ObservableProperty]
    public partial RealInstallationWrites? Writes { get; private set; }

    [ObservableProperty]
    public partial RealInstallationWrites? ConfigWrites { get; private set; }

    public InstallationPorts? Ports { get; private set; }

    public string? InstallationId => Selected?.Id.ToString();

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var selected = await Task.Run(_store.Selected, cancellationToken);
        Writes = await Task.Run(_store.RealInstallationWrites, cancellationToken);
        ConfigWrites = await Task.Run(_store.ConfigWrites, cancellationToken);
        if (selected is not null)
        {
            var (ports, capabilities) = await Task.Run(() => (PortsOf(selected.Installation), _evaluate.Execute(selected.Installation)), cancellationToken);
            Ports = ports;
            Capabilities = capabilities;
        }

        Selected = selected;
        IsLoaded = true;
        _loaded.TrySetResult();
    }

    public async Task<InstallationSelection> SelectAsync(string folder, CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => _select.ExecuteAsync(folder, cancellationToken), cancellationToken);
        if (result is InstallationSelected selected)
        {
            await _createProfile.ExecuteAsync(cancellationToken);
            Ports = await Task.Run(() => PortsOf(selected.Installation.Installation), cancellationToken);
            Capabilities = selected.Capabilities;
            Selected = selected.Installation;
            SelectedLog(_logger, selected.Installation.Installation.Root, selected.Capabilities.Apply.State);
        }

        return result;
    }

    public bool IsMissing => IsLoaded
        && (Selected is null || Capabilities.Apply.Reason is CapabilityReason.DeadlockNotFound or CapabilityReason.OutsideSteamLibrary);

    public bool NeedsWritePermission => Selected is not null && Writes is null
        && Capabilities.Apply.Reason is CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown;

    public async Task LocateAsync(CancellationToken cancellationToken)
    {
        if (!IsMissing)
        {
            return;
        }

        var before = Selected;
        var found = await Task.Run(() => _detect.Execute().Installations.OrderByDescending(installation => installation.BuildId).ToList(), cancellationToken);
        _locateAgain = _time.GetUtcNow() + LocateInterval;
        foreach (var installation in found)
        {
            if (Selected != before || await SelectAsync(installation.Root, cancellationToken) is InstallationSelected)
            {
                return;
            }
        }
    }

    public async Task DecideWritesAsync(bool granted, CancellationToken cancellationToken)
    {
        Writes = await Task.Run(() => _decideWrites.ExecuteAsync(granted, cancellationToken), cancellationToken);
        await RenewPortsAsync(cancellationToken);
        WritesDecidedLog(_logger, granted);
    }

    public async Task DecideConfigWritesAsync(bool granted, CancellationToken cancellationToken)
    {
        ConfigWrites = await Task.Run(() => _decideConfigWrites.ExecuteAsync(granted, cancellationToken), cancellationToken);
        await RenewPortsAsync(cancellationToken);
        ConfigWritesDecidedLog(_logger, granted);
    }

    private async Task RenewPortsAsync(CancellationToken cancellationToken)
    {
        if (Selected is { } selected)
        {
            var (ports, capabilities) = await Task.Run(() => (PortsOf(selected.Installation), _evaluate.Execute(selected.Installation)), cancellationToken);
            if (Selected == selected)
            {
                Ports = ports;
                Capabilities = capabilities;
            }
        }
    }

    public async Task PollAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ProbeInterval, _time);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            await EvaluateAsync(cancellationToken);
            if (IsMissing && _time.GetUtcNow() >= _locateAgain)
            {
                await LocateAsync(cancellationToken);
            }
        }
    }

    public async Task EvaluateAsync(CancellationToken cancellationToken)
    {
        if (Selected is { } selected)
        {
            var capabilities = await Task.Run(() => _evaluate.Execute(selected.Installation), cancellationToken);
            if (Selected == selected)
            {
                Capabilities = capabilities;
            }
        }
    }

    public InstallationCapabilities EvaluateNow() => _evaluate.Execute(Selected?.Installation);

    public string ReadBuild() => Selected is { } selected && _folders.Probe(selected.Installation.Root) is GameFolderFound found
        ? found.Installation.BuildId.ToString(CultureInfo.InvariantCulture)
        : Strings.Shell_Unknown;

    private InstallationPorts? PortsOf(GameInstallation installation)
    {
        try
        {
            return _ports(installation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            PortsUnavailableLog(_logger, exception, installation.Root);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Instalación elegida: {Root}; aplicar: {Apply}")]
    private static partial void SelectedLog(ILogger logger, string root, FrogLock.Core.Common.CapabilityState apply);

    [LoggerMessage(Level = LogLevel.Information, Message = "Permiso para escribir en las instalaciones de Deadlock: {Granted}")]
    private static partial void WritesDecidedLog(ILogger logger, bool granted);

    [LoggerMessage(Level = LogLevel.Information, Message = "Permiso para escribir en los archivos de Config: {Granted}")]
    private static partial void ConfigWritesDecidedLog(ILogger logger, bool granted);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo abrir el árbol administrado de {Root}")]
    private static partial void PortsUnavailableLog(ILogger logger, Exception exception, string root);
}
