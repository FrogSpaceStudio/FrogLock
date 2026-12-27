using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public interface IInstallationStore
{
    SelectedInstallation Save(WriteTransaction batch, GameInstallation installation, DateTimeOffset selectedAt);

    void SaveCapabilities(WriteTransaction batch, Guid installationId, IReadOnlyList<Capability> capabilities);

    SelectedInstallation? Selected();

    IReadOnlyList<Capability> CapabilitiesOf(Guid installationId);

    RealInstallationWrites? RealInstallationWrites();

    void SaveRealInstallationWrites(WriteTransaction batch, DateTimeOffset? grantedAt);

    RealInstallationWrites? ConfigWrites();

    void SaveConfigWrites(WriteTransaction batch, DateTimeOffset? grantedAt);
}

public sealed record SelectedInstallation(Guid Id, GameInstallation Installation, DateTimeOffset SelectedAt);
