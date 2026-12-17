namespace FrogLock.Core.Deployment;

public interface IInstallationLock
{
    IDisposable? TryAcquire(string managedRoot);
}
