using FrogLock.Core.Common;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.ConfigFiles;

public sealed class RecoverConfigFiles(
    IConfigFiles files,
    IManagedTree tree,
    IDeploymentJournal journal,
    IInstallationLock installationLock,
    IBlobStore store,
    IWriteBatch writes,
    TimeProvider time,
    Func<GameRunState> probeGame)
{
    private readonly ConfigFileClose _close = new(files, tree, store, writes, time);

    public async Task<ConfigFilesRecovery> ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = installationLock.TryAcquire(tree.ManagedRoot);
        if (lease is null)
        {
            return new ConfigFilesRecovery(Closed: false);
        }

        var closed = false;
        var waitsForGame = false;
        string? keptAt = null;
        foreach (var entry in journal.Scan().Where(entry => entry.Status == JournalStatus.Open))
        {
            if (entry.OperationId is not { } operation || journal.Read(operation) is not [OperationBegun begun, ..] events || begun.OperationId != operation)
            {
                continue;
            }

            var registered = events.ElementAtOrDefault(1) as ConfigFileRegistered;
            if (registered is null && events.Count > 1)
            {
                continue;
            }

            using var writer = journal.Reopen(operation);
            if (registered is null)
            {
                await _close.ExecuteAsync(operation, writer, CloseOutcome.Aborted).ConfigureAwait(false);
            }
            else
            {
                var (_, kept, waits) = await _close.SettleAsync(operation, registered, writer, CloseOutcome.Completed, probeGame).ConfigureAwait(false);
                if (waits)
                {
                    waitsForGame = true;
                    continue;
                }

                keptAt = kept;
            }

            closed = true;
        }

        return new ConfigFilesRecovery(closed, keptAt, waitsForGame);
    }
}

public sealed record ConfigFilesRecovery(bool Closed, string? KeptAt = null, bool WaitsForGame = false);

internal sealed class ConfigFileClose(IConfigFiles files, IManagedTree tree, IBlobStore store, IWriteBatch writes, TimeProvider time)
{
    private readonly OperationClose _close = new(tree, store, writes, time);

    public async Task<(bool Placed, string? KeptAt, bool WaitsForGame)> SettleAsync(
        Guid operation, ConfigFileRegistered registered, IJournalWriter journal, CloseOutcome done, Func<GameRunState>? probeGame = null)
    {
        if (Settle(operation, registered, probeGame) is not (var placed, var kept))
        {
            return (false, null, WaitsForGame: true);
        }
        var setAside = await _close.ExecuteAsync(operation, journal, placed ? done : CloseOutcome.RolledBack, expectedDisplaced: registered.Sha256).ConfigureAwait(false);
        return (placed, (kept ?? setAside) is { } path ? $"{RecoveryPlan.RecoveredFolder(operation)}/{path.Path}" : null, WaitsForGame: false);
    }

    public Task ExecuteAsync(Guid operation, IJournalWriter journal, CloseOutcome outcome) =>
        _close.ExecuteAsync(operation, journal, outcome, expectedDisplaced: null);

    private static bool GameAllows(ConfigFileRegistered registered, string? current, Func<GameRunState>? probeGame) =>
        probeGame is null || registered.File != ConfigFile.GameInfo
        || (current is null ? probeGame() != GameRunState.SteamUpdating : current != registered.Sha256 || probeGame() == GameRunState.Closed);

    private (bool Placed, StepPath? Kept)? Settle(Guid operation, ConfigFileRegistered registered, Func<GameRunState>? probeGame)
    {
        var file = registered.File;
        var identity = tree.IdentityOf(operation, file.Displaced);
        var displaced = files.DisplacedSha256(file, operation);
        var current = files.Sha256Of(file);
        if (current == registered.Sha256)
        {
            if (displaced == registered.ExpectedSha256 && identity is { } known && !tree.DeleteIfUnchanged(operation, file.Displaced, known))
            {
                displaced = files.DisplacedSha256(file, operation);
            }

            if (displaced is null || displaced == registered.ExpectedSha256)
            {
                return (true, null);
            }
        }

        if (displaced is not null)
        {
            if (!GameAllows(registered, current, probeGame))
            {
                return null;
            }

            files.PutBack(file, operation, registered.Sha256);
            displaced = files.DisplacedSha256(file, operation);
        }

        return (false, displaced is null || displaced == registered.ExpectedSha256 ? null : file.Displaced);
    }
}
