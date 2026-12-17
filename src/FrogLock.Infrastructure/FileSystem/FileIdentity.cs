using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal readonly record struct FileIdentity(uint VolumeSerial, ulong FileId, long Size, DateTime LastWriteUtc)
{
    public static FileIdentity Of(string path)
    {
        using var handle = Native.FileSystem.Open(path, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open,
            Native.FileSystem.OpenReparsePoint | Native.FileSystem.BackupSemantics);
        var information = Native.FileSystem.Query(handle);
        return new FileIdentity(information.VolumeSerialNumber, information.FileIndex, information.Size, information.LastWriteUtc);
    }
}
