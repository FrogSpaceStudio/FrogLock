using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public sealed class SelectInstallation(
    IGameFolderProbe folders,
    EvaluateCapabilities capabilities,
    IInstallationStore installations,
    IWriteBatch writes,
    TimeProvider time)
{
    public async Task<InstallationSelection> ExecuteAsync(string folder, CancellationToken cancellationToken)
    {
        var probed = folders.Probe(folder);
        if (probed is not GameFolderFound found)
        {
            var rejected = (GameFolderRejected)probed;
            return new InstallationRejected(rejected.Folder, rejected.Reason, rejected.Detail, rejected.Cause);
        }

        var evaluated = capabilities.Evaluate(found);
        var selected = await writes.ExecuteAsync(batch =>
        {
            var installation = installations.Save(batch, found.Installation, time.GetUtcNow());
            installations.SaveCapabilities(batch, installation.Id, [evaluated.Apply, evaluated.Launch]);
            return installation;
        }, cancellationToken).ConfigureAwait(false);
        return new InstallationSelected(selected, evaluated);
    }
}

public abstract record InstallationSelection;

public sealed record InstallationSelected(SelectedInstallation Installation, InstallationCapabilities Capabilities) : InstallationSelection;

public sealed record InstallationRejected(string Folder, CapabilityReason Reason, string Detail, Failure? Cause = null) : InstallationSelection;
