using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Installations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.ConfigFiles;

public sealed class ReplaceConfigFile(
    IConfigFiles files,
    IManagedTree tree,
    IDeploymentJournal journal,
    IInstallationLock installationLock,
    IBlobStore store,
    IWriteBatch writes,
    TimeProvider time)
{

    private readonly ConfigFileClose _close = new(files, tree, store, writes, time);

    public async Task<ConfigFileReplacement> ExecuteAsync(ConfigFileChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change.Expected.TooLarge || change.Content.Length > change.File.MaxBytes)
        {
            throw new ArgumentException($"Un {change.File} de más de {change.File.MaxBytes} bytes no se cambia.", nameof(change));
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (change.Expected.IsLink)
        {
            return new ConfigFileReplacement(ConfigFileReplaceStatus.Failed);
        }

        try
        {
            var current = files.Read(change.File);
            if (current.IsReadOnly)
            {
                return new ConfigFileReplacement(ConfigFileReplaceStatus.ReadOnly);
            }

            if (change is ConVarsChange && !current.Exists)
            {
                return new ConfigFileReplacement(HasUnfinished() ? ConfigFileReplaceStatus.Unfinished : ConfigFileReplaceStatus.Missing);
            }

            if (!GameAllows(change))
            {
                return new ConfigFileReplacement(ConfigFileReplaceStatus.GameNotClosed);
            }

            using var lease = installationLock.TryAcquire(tree.ManagedRoot);
            if (lease is null)
            {
                return new ConfigFileReplacement(ConfigFileReplaceStatus.Busy);
            }

            if (HasUnfinished())
            {
                return new ConfigFileReplacement(ConfigFileReplaceStatus.Unfinished);
            }

            var registered = new ConfigFileRegistered(
                change.File, change.Expected.Exists ? CanonicalHash.Of(change.Expected.Bytes.Span) : null, CanonicalHash.Of(change.Content.Span));
            using var writer = journal.Begin(new OperationBegun(change.OperationId, change.InstallationId, registered.Sha256, change.Build, time.GetUtcNow()));
            return await RunAsync(change, registered, writer).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return new ConfigFileReplacement(ConfigFileReplaceStatus.Failed, Failure.Of(exception));
        }
    }

    private async Task<ConfigFileReplacement> RunAsync(ConfigFileChange change, ConfigFileRegistered registered, IJournalWriter writer)
    {
        Failure? cause = null;
        var gameOpened = false;
        var replacing = false;
        try
        {
            writer.Append(registered);
            if (change.Expected.Exists)
            {
                files.KeepCopy(change.File, change.Expected.Bytes);
            }

            files.Stage(change.File, change.OperationId, change.Content);
            if (files.Sha256Of(change.File) == registered.ExpectedSha256 && !(gameOpened = !GameAllows(change)))
            {
                replacing = true;
                files.Replace(change.File, change.OperationId, change.Expected.Exists, (change as ConVarsChange)?.TakeOver);
            }
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            cause = Failure.Of(exception);
        }

        if (!replacing)
        {
            await _close.ExecuteAsync(change.OperationId, writer, CloseOutcome.RolledBack).ConfigureAwait(false);
            return gameOpened ? new ConfigFileReplacement(ConfigFileReplaceStatus.GameNotClosed) : Undone(cause);
        }

        var (placed, keptAt, _) = await _close.SettleAsync(change.OperationId, registered, writer, CloseOutcome.Committed).ConfigureAwait(false);
        if (placed)
        {
            return new ConfigFileReplacement(ConfigFileReplaceStatus.Replaced);
        }

        return Undone(cause is null || IsAnother(registered) ? null : cause) with { KeptAt = keptAt };
    }

    private bool HasUnfinished() => journal.Scan().Any(entry => entry.Status != JournalStatus.Closed);

    private static bool GameAllows(ConfigFileChange change) => change is not ConVarsChange conVars || conVars.ProbeGame() == GameRunState.Closed;

    private bool IsAnother(ConfigFileRegistered registered)
    {
        try
        {
            return files.Sha256Of(registered.File) != registered.ExpectedSha256;
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private static ConfigFileReplacement Undone(Failure? cause) =>
        cause is null ? new ConfigFileReplacement(ConfigFileReplaceStatus.ChangedOutside) : new ConfigFileReplacement(ConfigFileReplaceStatus.Failed, cause);
}

public abstract record ConfigFileChange(
    ConfigFile File, Guid OperationId, string InstallationId, string Build, ConfigFileContent Expected, ReadOnlyMemory<byte> Content);

public sealed record AutoexecChange(Guid OperationId, string InstallationId, string Build, ConfigFileContent Expected, ReadOnlyMemory<byte> Content)
    : ConfigFileChange(ConfigFile.Autoexec, OperationId, InstallationId, Build, Expected, Content);

public sealed record ConVarsChange(
    Guid OperationId, string InstallationId, string Build, ConfigFileContent Expected, ReadOnlyMemory<byte> Content,
    Func<GameRunState> ProbeGame, ConVarSetting? TakeOver)
    : ConfigFileChange(ConfigFile.GameInfo, OperationId, InstallationId, Build, Expected, Content);

public sealed record ConfigFileReplacement(ConfigFileReplaceStatus Status, Failure? Cause = null, string? KeptAt = null);

public enum ConfigFileReplaceStatus
{
    Replaced,

    Busy,

    Unfinished,

    ReadOnly,

    GameNotClosed,

    Missing,

    ChangedOutside,

    Failed,
}
