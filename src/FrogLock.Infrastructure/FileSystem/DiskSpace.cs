using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal static class DiskSpace
{
    public static long AvailableBytes(string directory) => Native.FileSystem.AvailableBytes(directory);
}
