using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.AppUpdate;
using FrogLock.Core.Settings;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

public enum AppUpdatePhase
{
    Idle,
    Checking,
    Downloading,

    Closing,
}

public sealed partial class AppUpdateState : ObservableObject
{
    private readonly CheckForAppUpdate _check;
    private readonly InstallAppUpdate _install;
    private readonly CurrentSettings _settings;
    private readonly Func<AppUpdateGate> _gate;
    private readonly Action _exit;
    private readonly ILogger<AppUpdateState> _logger;
    private Action? _cancelDownload;

    public AppUpdateState(CheckForAppUpdate check, InstallAppUpdate install, CurrentSettings settings, AppVersion installed, Func<AppUpdateGate> gate,
        Action exit, ILogger<AppUpdateState> logger)
    {
        _check = check;
        _install = install;
        _settings = settings;
        _gate = gate;
        _exit = exit;
        _logger = logger;
        Installed = installed;
    }

    public AppVersion Installed { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithdrawn), nameof(Available), nameof(HasUpdate))]
    public partial AppUpdateCheck? Last { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithdrawn), nameof(Available), nameof(HasUpdate), nameof(IsBusy))]
    public partial AppUpdatePhase Phase { get; private set; }

    [ObservableProperty]
    public partial long Received { get; private set; }

    [ObservableProperty]
    public partial AppUpdateOutcome? Stopped { get; private set; }

    [ObservableProperty]
    public partial FeedUnavailableReason? DownloadFailure { get; private set; }

    public bool IsWithdrawn => !_settings.Allows(DataFlow.AppUpdates)
        && Phase is AppUpdatePhase.Idle or AppUpdatePhase.Checking
        && Last?.Status != AppUpdateStatus.NotConfigured;

    public ReleaseManifest? Available => !IsWithdrawn && Last is { Status: AppUpdateStatus.Available, Manifest: { } manifest } ? manifest : null;

    public bool HasUpdate => Available is not null && Phase != AppUpdatePhase.Closing;

    public bool IsBusy => Phase != AppUpdatePhase.Idle;

    public AppUpdateOutcome? Block => _gate() switch
    {
        { Game: Core.Installations.GameRunState.Running or Core.Installations.GameRunState.Starting } => AppUpdateOutcome.GameOpen,
        { GameOperationPending: true } => AppUpdateOutcome.GameOperationPending,
        _ => null,
    };

    public void GateChanged() => OnPropertyChanged(nameof(Block));

    public void PermissionChanged()
    {
        OnPropertyChanged(nameof(IsWithdrawn));
        OnPropertyChanged(nameof(Available));
        OnPropertyChanged(nameof(HasUpdate));
    }

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (Phase != AppUpdatePhase.Idle)
        {
            return;
        }

        Phase = AppUpdatePhase.Checking;
        try
        {
            Last = await _check.ExecuteAsync(cancellationToken);
            CheckedLog(_logger, Last.Status, Last.Rejection, Last.Unavailable, Last.Manifest?.Version.Text);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CheckFailedLog(_logger, exception);
        }
        finally
        {
            Phase = AppUpdatePhase.Idle;
        }
    }

    [RelayCommand]
    private Task CheckNowAsync() => CheckAsync(CancellationToken.None);

    [RelayCommand]
    private async Task UpdateAsync()
    {
        if (Available is not { } manifest || Phase != AppUpdatePhase.Idle)
        {
            return;
        }

        Stopped = null;
        DownloadFailure = null;
        Received = 0;
        Phase = AppUpdatePhase.Downloading;
        using var download = new CancellationTokenSource();
        _cancelDownload = download.Cancel;
        try
        {
            var outcome = await _install.ExecuteAsync(manifest, _gate, new Progress<long>(bytes => Received = bytes), download.Token);
            if (outcome == AppUpdateOutcome.Launched)
            {
                Phase = AppUpdatePhase.Closing;
                LaunchedLog(_logger, manifest.Version.Text);
                _exit();
                return;
            }

            Stopped = outcome;
            StoppedLog(_logger, outcome);
        }
        catch (OperationCanceledException)
        {
        }
        catch (AppUpdateUnavailableException unavailable)
        {
            DownloadFailure = unavailable.Reason;
            DownloadFailedLog(_logger, unavailable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            DownloadFailure = FeedUnavailableReason.Refused;
            DownloadFailedLog(_logger, exception);
        }
        finally
        {
            _cancelDownload = null;
            if (Phase != AppUpdatePhase.Closing)
            {
                Phase = AppUpdatePhase.Idle;
            }
        }
    }

    [RelayCommand]
    private void Cancel() => _cancelDownload?.Invoke();

    [LoggerMessage(Level = LogLevel.Information, Message = "Versiones de FrogLock: {Status}, rechazo {Rejection}, sin aviso {Unavailable}, anuncia {Version}.")]
    private static partial void CheckedLog(ILogger logger, AppUpdateStatus status, FeedRejection? rejection, FeedUnavailableReason? unavailable, string? version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo completar la comprobación de versiones.")]
    private static partial void CheckFailedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Instalador de FrogLock {Version} comprobado y en marcha: FrogLock se cierra.")]
    private static partial void LaunchedLog(ILogger logger, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Actualizar se detuvo: {Outcome}.")]
    private static partial void StoppedLog(ILogger logger, AppUpdateOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "El instalador de FrogLock no llegó entero o no se pudo lanzar.")]
    private static partial void DownloadFailedLog(ILogger logger, Exception exception);
}
