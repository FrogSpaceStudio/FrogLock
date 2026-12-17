namespace FrogLock.Core.Installations;

public sealed class RealInstallationWrites
{
    private RealInstallationWrites(DateTimeOffset grantedAt) => GrantedAt = grantedAt;

    public DateTimeOffset GrantedAt { get; }

    public static RealInstallationWrites Granted(DateTimeOffset grantedAt) => new(grantedAt);
}
