using FrogLock.Core.Common;
using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Deployment.ConfigFiles;

namespace FrogLock.Core.Personalization.Autoexec;

public sealed class SaveAutoexec(IAutoexecStore store, IWriteBatch writes, IConfigFiles files, ReplaceConfigFile replace, RecoverConfigFiles recover)
{
    private readonly UpdateConfigFile _update = new(files, replace, recover);

    public async Task<AutoexecOutcome> ExecuteAsync(
        Guid operationId, Guid installationId, string build, Capability config, AutoexecResolution resolution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.IsAvailable)
        {
            return new AutoexecNotSaved(new Failure(FailureCode.AutoexecNotAllowed) { Number = (long)config.Reason, Detail = config.Detail, Cause = config.Cause });
        }

        AutoexecOutcome? decided = null;
        var (hadBlock, hasBlock) = (false, false);
        var update = await _update.ExecuteAsync(ConfigFile.Autoexec, operationId, async (operation, content) =>
        {
            if (!AutoexecBlock.TryRead(content, out var document, out var rejection))
            {
                decided = Unreadable(rejection.Value);
                return null;
            }

            hadBlock = store.HasBlock(installationId);
            var choices = store.Choices(installationId);
            var state = AutoexecBlock.StateOf(document, choices, hadBlock);
            var waits = state is AutoexecBlockState.Edited or AutoexecBlockState.Missing;
            if (waits && resolution == AutoexecResolution.None)
            {
                decided = new AutoexecNeedsDecision(state);
                return null;
            }

            var change = waits && resolution == AutoexecResolution.AdoptTheirs
                ? await AdoptAsync(installationId, document, cancellationToken).ConfigureAwait(false)
                : Change.Of(document, choices, waits ? IsNotOurs : null);
            hasBlock = change.HasBlock;
            decided = !change.Fits ? Unreadable(AutoexecRejection.TooLarge) : new AutoexecSaved(change.Patch.Changed);
            return change is { Fits: true, Patch.Changed: true }
                ? new AutoexecChange(operation, installationId.ToString(), build, content, change.Patch.Bytes)
                : null;
        }, cancellationToken).ConfigureAwait(false);

        var outcome = update.Status switch
        {
            null or ConfigFileReplaceStatus.Replaced => decided!,
            ConfigFileReplaceStatus.Busy => NotSaved(FailureCode.AutoexecInstallationBusy),
            ConfigFileReplaceStatus.Unfinished => NotSaved(FailureCode.AutoexecUnfinishedOperation),
            ConfigFileReplaceStatus.ReadOnly => NotSaved(FailureCode.AutoexecReadOnly),
            ConfigFileReplaceStatus.ChangedOutside => NotSaved(FailureCode.AutoexecChangedWhileSaving),
            _ => new AutoexecNotSaved(new Failure(FailureCode.AutoexecWriteFailed) { Cause = update.Cause }),
        };
        if (outcome is AutoexecSaved)
        {
            await SaveHasBlockAsync(installationId, hadBlock, hasBlock).ConfigureAwait(false);
        }

        return outcome with { KeptAt = update.KeptAt };

        static AutoexecNotSaved NotSaved(FailureCode code) => new(new Failure(code));
    }

    private static AutoexecNotSaved Unreadable(AutoexecRejection rejection) => new(new Failure(FailureCode.AutoexecUnreadable) { Number = (long)rejection });

    private Task<Change> AdoptAsync(Guid installationId, AutoexecDocument document, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            var adopted = AutoexecBlock.Adopt(document.Block, store.Choices(batch, installationId));
            var change = Change.Of(document, adopted, IsNotOurs);
            if (change.Fits)
            {
                store.Save(batch, installationId, adopted);
            }

            return change;
        }, cancellationToken);

    private static bool IsNotOurs(AutoexecLine line) => AutoexecBlock.Read(line.Text) is null;

    private Task SaveHasBlockAsync(Guid installationId, bool hadBlock, bool hasBlock) =>
        hadBlock == hasBlock ? Task.CompletedTask : writes.ExecuteAsync(batch => store.SaveHasBlock(batch, installationId, hasBlock), CancellationToken.None);

    private sealed record Change(AutoexecPatch Patch, bool HasBlock)
    {
        public bool Fits => Patch.Bytes.Length <= AutoexecDocument.MaxBytes;

        public static Change Of(AutoexecDocument document, IReadOnlyList<AutoexecChoice> choices, Predicate<AutoexecLine>? release = null)
        {
            var lines = AutoexecBlock.LinesOf(choices);
            return new Change(AutoexecPatcher.Apply(document, lines, release), lines.Count > 0);
        }
    }
}

public enum AutoexecResolution
{
    None,

    UseMine,

    AdoptTheirs,
}

public abstract record AutoexecOutcome(string? KeptAt) : ConfigOutcome(KeptAt);

public sealed record AutoexecSaved(bool Changed, string? KeptAt = null) : AutoexecOutcome(KeptAt);

public sealed record AutoexecNeedsDecision(AutoexecBlockState Block, string? KeptAt = null) : AutoexecOutcome(KeptAt);

public sealed record AutoexecNotSaved(Failure Failure, string? KeptAt = null) : AutoexecOutcome(KeptAt);
