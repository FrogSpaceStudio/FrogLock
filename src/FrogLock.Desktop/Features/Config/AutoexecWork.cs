using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed class AutoexecWork(InstallationState installations, LaunchRequests requests, TimeProvider time)
    : ConfigWork(OperationKind.Autoexec, FailureCode.AutoexecWriteFailed, installations, requests, time)
{
    public string InputOf(AutoexecResolution resolution) => resolution switch
    {
        AutoexecResolution.UseMine => Answer(UseMine),
        AutoexecResolution.AdoptTheirs => Answer(Adopt),
        _ => Save,
    };

    protected override async Task<ConfigOutcome> SaveCoreAsync(
        Guid operation, Guid installation, InstallationPorts ports, string build, Capability config, string answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var resolution = answer switch
        {
            UseMine => AutoexecResolution.UseMine,
            Adopt => AutoexecResolution.AdoptTheirs,
            _ => AutoexecResolution.None,
        };
        return await ports.Autoexec.Save.ExecuteAsync(operation, installation, build, config, resolution, cancellationToken).ConfigureAwait(false);
    }

    protected override Failure? FailureOf(ConfigOutcome outcome) => (outcome as AutoexecNotSaved)?.Failure;
}
