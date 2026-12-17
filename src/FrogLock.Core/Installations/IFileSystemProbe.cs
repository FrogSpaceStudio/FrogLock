namespace FrogLock.Core.Installations;

public interface IFileSystemProbe
{
    FileSystemProbeResult Probe(string directory);
}

public sealed record FileSystemProbeResult(bool CanWrite, string FileSystem, bool IsNetworkDrive, Durability Durability);

public enum Durability
{
    Limited,

    Full,
}
