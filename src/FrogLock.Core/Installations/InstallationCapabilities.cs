using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public sealed record InstallationCapabilities(Capability Apply, Capability Launch, GameRunState? Game)
{
    public const string ApplyKey = "installation.apply";

    public const string LaunchKey = "installation.launch";

    public const string ConfigKey = "installation.config";

    public Capability Config { get; init; } = Apply with { Key = ConfigKey };

    public bool RequiresClosedDeclaration => Apply.IsAvailable && Game == GameRunState.Unknown;
}
