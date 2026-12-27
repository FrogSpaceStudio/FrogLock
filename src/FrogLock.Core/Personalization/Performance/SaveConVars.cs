using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Installations;

namespace FrogLock.Core.Personalization.Performance;

public sealed class SaveConVars(
    IConVarStore store, IPerformanceStore configs, IWriteBatch writes, IConfigFiles files, ReplaceConfigFile replace, RecoverConfigFiles recover,
    Func<GameRunState> probeGame)
{

    private readonly UpdateConfigFile _update = new(files, replace, recover);

    public async Task<ConVarsOutcome> ExecuteAsync(
        Guid operationId, Guid installationId, string build, Capability config, ConVarsResolution resolution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.IsAvailable)
        {
            return new ConVarsNotSaved(new Failure(FailureCode.ConVarsNotAllowed) { Number = (long)config.Reason, Detail = config.Detail, Cause = config.Cause });
        }

        ConVarsOutcome? decided = null;
        ConVarSetting? takeOver = null;
        string? noted = null;
        var update = await _update.ExecuteAsync(ConfigFile.GameInfo, operationId, async (operation, content) =>
        {
            ReadOnlyMemory<byte> bytes;
            (takeOver, noted) = (null, null);
            if (ConVarsBlock.TryRead(content, out var document, out var rejection))
            {
                var chosen = ChosenConVars.Of(store.All(installationId), configs.Find(installationId));
                noted = chosen.FieldOfView?.Replaces;
                (decided, bytes, takeOver) = await DecideAsync(installationId, document, chosen, resolution, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                (decided, bytes) = (Unreadable(rejection.Value), default);
            }

            return decided is ConVarsSaved { Changed: true } || rejection == ConVarsRejection.Missing
                ? new ConVarsChange(operation, installationId.ToString(), build, content, bytes, probeGame, takeOver)
                : null;
        }, cancellationToken).ConfigureAwait(false);

        ConVarsOutcome outcome = update switch
        {
            { Status: null or ConfigFileReplaceStatus.Replaced or ConfigFileReplaceStatus.Missing } => decided!,
            { Status: ConfigFileReplaceStatus.GameNotClosed } or { Status: ConfigFileReplaceStatus.Unfinished, WaitsForGame: true } => new ConVarsWaitsForGame(),
            { Status: ConfigFileReplaceStatus.Busy } => NotSaved(FailureCode.ConVarsInstallationBusy),
            { Status: ConfigFileReplaceStatus.Unfinished } => NotSaved(FailureCode.ConVarsUnfinishedOperation),
            { Status: ConfigFileReplaceStatus.ReadOnly } => NotSaved(FailureCode.ConVarsReadOnly),
            { Status: ConfigFileReplaceStatus.ChangedOutside } => NotSaved(FailureCode.ConVarsChangedWhileSaving),
            _ => new ConVarsNotSaved(new Failure(FailureCode.ConVarsWriteFailed) { Cause = update.Cause }),
        };
        if (noted is not null && outcome is ConVarsSaved or ConVarsSetElsewhere)
        {
            var isGone = takeOver is not null && outcome is ConVarsSaved;
            await writes.ExecuteAsync(batch => Forget(batch, installationId, noted, isGone), CancellationToken.None).ConfigureAwait(false);
        }

        return outcome with { KeptAt = update.KeptAt };

        static ConVarsNotSaved NotSaved(FailureCode code) => new(new Failure(code));
    }

    private bool Forget(WriteTransaction batch, Guid installationId, string noted, bool isGone)
    {
        var chosen = store.Find(batch, installationId, FieldOfView.Name);
        var after = chosen switch
        {
            { Replaces: null } when isGone => chosen with { IsOn = true },
            { Replaces: { } line } when line == noted => chosen with { Replaces = null },
            _ => chosen,
        };
        if (after is null || after == chosen)
        {
            return false;
        }

        store.Save(batch, installationId, after);
        return true;
    }

    private static ConVarsNotSaved Unreadable(ConVarsRejection rejection) => new(new Failure(FailureCode.ConVarsUnreadable) { Number = (long)rejection });

    private async Task<(ConVarsOutcome Outcome, ReadOnlyMemory<byte> Bytes, ConVarSetting? TakeOver)> DecideAsync(
        Guid installationId, ConVarsDocument document, ChosenConVars chosen, ConVarsResolution resolution, CancellationToken cancellationToken)
    {
        if (new ConVarsBlock(document, chosen).State != ConVarsBlockState.Edited || resolution == ConVarsResolution.UseMine)
        {
            return Calculate(document, chosen);
        }

        if (resolution != ConVarsResolution.AdoptTheirs)
        {
            return (new ConVarsNeedsDecision(), default, null);
        }

        return await writes.ExecuteAsync(batch =>
        {
            var current = ChosenConVars.Of(store.All(batch, installationId), configs.Find(batch, installationId));
            if (new ConVarsBlock(document, current).Adoptable() is not { } adopted)
            {
                return (new ConVarsNeedsDecision(), default, null);
            }

            var calculated = Calculate(document, adopted);
            if (calculated.Outcome is ConVarsSaved)
            {
                foreach (var choice in adopted.Own)
                {
                    store.Save(batch, installationId, choice);
                }

                if (adopted.Performance.Config is { } config)
                {
                    configs.Save(batch, installationId, config);
                }
            }

            return calculated;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static (ConVarsOutcome Outcome, ReadOnlyMemory<byte> Bytes, ConVarSetting? TakeOver) Calculate(ConVarsDocument document, ChosenConVars chosen)
    {
        var block = new ConVarsBlock(document, chosen);
        if (block.StaysEdited)
        {
            return (new ConVarsSetElsewhere(), default, null);
        }

        var patch = ConVarsPatcher.Apply(document, block.Settings, block.TakeOver);
        return patch.Bytes.Length > ConfigFile.GameInfo.MaxBytes ? (Unreadable(ConVarsRejection.Unreadable), default, null)
            : block.IsHeldBack && !patch.Changed ? (new ConVarsSetElsewhere(), default, null)
            : (new ConVarsSaved(patch.Changed), patch.Bytes, block.TakeOver);
    }
}

public enum ConVarsResolution
{
    None,

    UseMine,

    AdoptTheirs,
}

public abstract record ConVarsOutcome(string? KeptAt) : ConfigOutcome(KeptAt);

public sealed record ConVarsSaved(bool Changed, string? KeptAt = null) : ConVarsOutcome(KeptAt);

public sealed record ConVarsNeedsDecision(string? KeptAt = null) : ConVarsOutcome(KeptAt);

public sealed record ConVarsSetElsewhere(string? KeptAt = null) : ConVarsOutcome(KeptAt);

public sealed record ConVarsWaitsForGame(string? KeptAt = null) : ConVarsOutcome(KeptAt);

public sealed record ConVarsNotSaved(Failure Failure, string? KeptAt = null) : ConVarsOutcome(KeptAt);
