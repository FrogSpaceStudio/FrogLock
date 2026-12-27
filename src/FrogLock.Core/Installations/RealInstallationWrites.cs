namespace FrogLock.Core.Installations;

public sealed class RealInstallationWrites
{
    private RealInstallationWrites(WriteScope scope, DateTimeOffset grantedAt)
    {
        Scope = scope;
        GrantedAt = grantedAt;
    }

    public WriteScope Scope { get; }

    public DateTimeOffset GrantedAt { get; }

    public static RealInstallationWrites Granted(DateTimeOffset grantedAt) => new(WriteScope.Mods, grantedAt);

    public static RealInstallationWrites GrantedForConfig(DateTimeOffset grantedAt) => new(WriteScope.Config, grantedAt);
}

public enum WriteScope
{
    Mods,

    Config,
}
