using System.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConfigFiles;

namespace FrogLock.Core.Personalization;

internal sealed class UpdateConfigFile(IConfigFiles files, ReplaceConfigFile replace, RecoverConfigFiles recover)
{
    public async Task<ConfigFileUpdate> ExecuteAsync(
        ConfigFile file, Guid operationId, Func<Guid, ConfigFileContent, Task<ConfigFileChange?>> calculate, CancellationToken cancellationToken)
    {
        string? keptAt = null;
        var (recovered, waitsForGame) = (false, false);
        for (var retried = false; ;)
        {
            ConfigFileContent content;
            try
            {
                content = files.Read(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
            {
                return Failed(exception);
            }

            if (await calculate(operationId, content).ConfigureAwait(false) is not { } change)
            {
                return new ConfigFileUpdate(null, null, keptAt);
            }

            var replacement = await replace.ExecuteAsync(change, cancellationToken).ConfigureAwait(false);
            Keep(replacement.KeptAt);
            switch (replacement.Status)
            {
                case ConfigFileReplaceStatus.Unfinished when !recovered:
                    recovered = true;
                    try
                    {
                        var recovery = await recover.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                        Keep(recovery.KeptAt);
                        waitsForGame = recovery.WaitsForGame;
                        if (recovery.Closed)
                        {
                            continue;
                        }

                        return Ended(replacement);
                    }
#pragma warning disable CA1031
                    catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
                    {
                        return Failed(exception);
                    }

                case ConfigFileReplaceStatus.ChangedOutside when !retried:
                    retried = true;
                    operationId = Guid.CreateVersion7();
                    continue;

                default:
                    return Ended(replacement);
            }
        }

        ConfigFileUpdate Ended(ConfigFileReplacement replacement) => new(replacement.Status, replacement.Cause, keptAt, waitsForGame);

        ConfigFileUpdate Failed(Exception exception) => new(ConfigFileReplaceStatus.Failed, Failure.Of(exception), keptAt);

        void Keep(string? path) => keptAt = keptAt is null ? path : path is null ? keptAt : $"{keptAt}, {path}";
    }
}

internal sealed record ConfigFileUpdate(ConfigFileReplaceStatus? Status, Failure? Cause, string? KeptAt, bool WaitsForGame = false);
