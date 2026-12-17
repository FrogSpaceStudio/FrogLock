using System.Runtime.Versioning;
using FrogLock.Core.Deployment;
using FrogLock.Core.Installations;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed class InstallationLock(RealInstallationWrites? realWrites = null) : IInstallationLock
{
    public const string StateDirectory = WritableGameRoot.StateFolder;
    public const string LockPath = StateDirectory + "/lock";

    public IDisposable? TryAcquire(string managedRoot) => WritableGameRoot.ForLock(managedRoot, realWrites).TryOpenExclusive(LockPath);
}
