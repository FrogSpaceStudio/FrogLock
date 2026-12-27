using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed class ConVarsWork(InstallationState installations, LaunchRequests requests, TimeProvider time)
    : ConfigWork(OperationKind.ConVars, FailureCode.ConVarsWriteFailed, installations, requests, time)
{
    public string InputOf(ConVarsResolution resolution) => resolution switch
    {
        ConVarsResolution.UseMine => Answer(UseMine),
        ConVarsResolution.AdoptTheirs => Answer(Adopt),
        _ => Save,
    };

    protected override async Task<ConfigOutcome> SaveCoreAsync(
        Guid operation, Guid installation, InstallationPorts ports, string build, Capability config, string answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var resolution = answer switch
        {
            UseMine => ConVarsResolution.UseMine,
            Adopt => ConVarsResolution.AdoptTheirs,
            _ => ConVarsResolution.None,
        };
        return await ports.ConVars.Save.ExecuteAsync(operation, installation, build, config, resolution, cancellationToken).ConfigureAwait(false);
    }

    protected override Failure? FailureOf(ConfigOutcome outcome) => (outcome as ConVarsNotSaved)?.Failure;
}
