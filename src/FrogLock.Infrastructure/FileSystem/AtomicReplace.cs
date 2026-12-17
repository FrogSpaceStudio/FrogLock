using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal static class AtomicReplace
{
    public static void Replace(string replaced, string replacement, string? backup)
    {
        Native.FileSystem.Replace(replaced, replacement, backup);
        DurableFile.Flush(replaced);
        if (backup is not null)
        {
            DurableFile.Flush(backup);
        }
    }
}
