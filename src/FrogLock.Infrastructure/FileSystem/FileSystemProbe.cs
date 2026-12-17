using System.ComponentModel;
using System.Runtime.Versioning;
using FrogLock.Core.Installations;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal sealed class FileSystemProbe : IFileSystemProbe
{
    public FileSystemProbeResult Probe(string directory)
    {
        var (handle, canCreate) = OpenDirectory(directory);
        using (handle)
        {
            var (fileSystem, readOnly) = Native.FileSystem.Volume(handle);
            var network = Native.FileSystem.FinalPath(handle).StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase);
            return new FileSystemProbeResult(canCreate && !readOnly, fileSystem, network, DurabilityOf(fileSystem, network));
        }
    }

    internal static Durability DurabilityOf(string fileSystem, bool isNetworkDrive) =>
        !isNetworkDrive && string.Equals(fileSystem, "NTFS", StringComparison.OrdinalIgnoreCase) ? Durability.Full : Durability.Limited;

    private static (SafeFileHandle Handle, bool CanCreate) OpenDirectory(string directory)
    {
        const uint flags = Native.FileSystem.BackupSemantics;
        try
        {
            return (Native.FileSystem.Open(directory, Native.FileSystem.ReadAttributes | Native.FileSystem.AddFileOrSubdirectory, Native.FileSystem.ShareAll, FileMode.Open, flags), true);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode is Native.FileSystem.ErrorAccessDenied or Native.FileSystem.ErrorWriteProtect)
        {
            return (Native.FileSystem.Open(directory, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open, flags), false);
        }
    }
}
