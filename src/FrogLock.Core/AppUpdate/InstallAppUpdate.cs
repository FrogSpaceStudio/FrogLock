using FrogLock.Core.Installations;
using FrogLock.Core.Settings;

namespace FrogLock.Core.AppUpdate;

public sealed record AppUpdateGate(GameRunState? Game, bool GameOperationPending);

public enum AppUpdateOutcome
{
    Launched,

    GameOpen,

    GameOperationPending,

    Withdrawn,

    CorruptDownload,
}

public sealed class InstallAppUpdate(IAppUpdateDownloader downloader, IAppInstaller installer, CurrentSettings settings)
{
    public async Task<AppUpdateOutcome> ExecuteAsync(ReleaseManifest manifest, Func<AppUpdateGate> gate, IProgress<long>? received,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(gate);
        if (!settings.Allows(DataFlow.AppUpdates))
        {
            return AppUpdateOutcome.Withdrawn;
        }

        if (Block(gate()) is { } before)
        {
            return before;
        }

        var setup = await downloader.DownloadAsync(manifest.Setup, received, cancellationToken).ConfigureAwait(false);
        if (setup.Size != manifest.Setup.Size || !string.Equals(setup.Sha256, manifest.Setup.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            downloader.Discard(setup);
            return AppUpdateOutcome.CorruptDownload;
        }

        if (Block(gate()) is { } after)
        {
            downloader.Discard(setup);
            return after;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            downloader.Discard(setup);
            cancellationToken.ThrowIfCancellationRequested();
        }

        installer.Launch(setup);
        return AppUpdateOutcome.Launched;
    }

    private static AppUpdateOutcome? Block(AppUpdateGate gate) =>
        gate.Game is GameRunState.Running or GameRunState.Starting ? AppUpdateOutcome.GameOpen
        : gate.GameOperationPending ? AppUpdateOutcome.GameOperationPending
        : null;
}
