using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static unsafe partial class FileSystem
{
    public const uint GenericRead = 0x8000_0000;
    public const uint GenericWrite = 0x4000_0000;
    public const uint ReadAttributes = 0x0080;

    public const uint Delete = 0x0001_0000;

    public const uint AddFileOrSubdirectory = 0x0002 | 0x0004;

    public const uint ShareAll = 0x1 | 0x2 | 0x4;

    public const uint ShareReadDelete = 0x1 | 0x4;

    public const uint OpenReparsePoint = 0x0020_0000;

    public const uint BackupSemantics = 0x0200_0000;

    public const uint AttributeDirectory = 0x0010;
    public const uint AttributeReparsePoint = 0x0400;

    public const int ErrorFileNotFound = 2;
    public const int ErrorPathNotFound = 3;
    public const int ErrorAccessDenied = 5;
    public const int ErrorHandleDiskFull = 39;
    public const int ErrorDiskFull = 112;
    public const int ErrorWriteProtect = 19;
    public const int ErrorSharingViolation = 32;
    public const int ErrorAlreadyExists = 183;

    public const int ErrorUnableToMoveReplacement2 = 1177;

    private const int FileDispositionInfo = 4;
    private const int FileDispositionInfoEx = 21;
    private const uint FileDispositionFlagDelete = 0x1;
    private const uint FileDispositionFlagPosixSemantics = 0x2;
    private const uint MoveFileReplaceExisting = 0x1;
    private const uint MoveFileWriteThrough = 0x8;
    private const uint FileReadOnlyVolume = 0x0008_0000;
    private const int MaxPath = 261;

    public static SafeFileHandle Open(string path, uint access, uint share, FileMode mode, uint flags)
    {
        var handle = CreateFileW(Extended(path), access, share, 0, (uint)mode, flags, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw Failure(error, "CreateFileW", path);
        }

        return handle;
    }

    public static Information Query(SafeFileHandle handle)
    {
        Information information;
        return GetFileInformationByHandle(handle, &information) ? information : throw Failure(Marshal.GetLastPInvokeError(), "GetFileInformationByHandle", "");
    }

    public static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[MaxPath];
        while (true)
        {
            uint length;
            fixed (char* chars = buffer)
            {
                length = GetFinalPathNameByHandleW(handle, chars, (uint)buffer.Length, 0);
            }

            if (length == 0)
            {
                throw Failure(Marshal.GetLastPInvokeError(), "GetFinalPathNameByHandleW", "");
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, (int)length);
            }

            buffer = new char[length];
        }
    }

    public static void MoveWriteThrough(string source, string destination, bool replaceExisting)
    {
        var flags = MoveFileWriteThrough | (replaceExisting ? MoveFileReplaceExisting : 0);
        if (!MoveFileExW(Extended(source), Extended(destination), flags))
        {
            throw Failure(Marshal.GetLastPInvokeError(), "MoveFileExW", $"{source} → {destination}");
        }
    }

    public static void Replace(string replaced, string replacement, string? backup)
    {
        if (!ReplaceFileW(Extended(replaced), Extended(replacement), backup is null ? null : Extended(backup), 0, 0, 0))
        {
            throw Failure(Marshal.GetLastPInvokeError(), "ReplaceFileW", $"{replacement} → {replaced}");
        }
    }

    public static void MarkForDeletion(SafeFileHandle handle)
    {
        byte deleteFile = 1;
        if (!SetFileInformationByHandle(handle, FileDispositionInfo, &deleteFile, sizeof(byte)))
        {
            throw Failure(Marshal.GetLastPInvokeError(), "SetFileInformationByHandle", "");
        }
    }

    public static void DeleteFreeingName(SafeFileHandle handle)
    {
        var flags = FileDispositionFlagDelete | FileDispositionFlagPosixSemantics;
        if (!SetFileInformationByHandle(handle, FileDispositionInfoEx, &flags, sizeof(uint)))
        {
            throw Failure(Marshal.GetLastPInvokeError(), "SetFileInformationByHandle", "");
        }
    }

    public static (string FileSystem, bool ReadOnly) Volume(SafeFileHandle handle)
    {
        var name = stackalloc char[MaxPath];
        uint serial, maximumComponentLength, flags;
        if (!GetVolumeInformationByHandleW(handle, null, 0, &serial, &maximumComponentLength, &flags, name, MaxPath))
        {
            throw Failure(Marshal.GetLastPInvokeError(), "GetVolumeInformationByHandleW", "");
        }

        return (new string(name), (flags & FileReadOnlyVolume) != 0);
    }

    public static long AvailableBytes(string directory)
    {
        ulong available, total, free;
        var path = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        return GetDiskFreeSpaceExW(Extended(path), &available, &total, &free) ? checked((long)available) : throw Failure(Marshal.GetLastPInvokeError(), "GetDiskFreeSpaceExW", directory);
    }

    public static string Extended(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }

        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    private static Win32Exception Failure(int error, string function, string path) =>
        new(error, $"{function} «{path}»: {new Win32Exception(error).Message}");

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, Information* information);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandleW(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileExW(string existingFileName, string newFileName, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReplaceFileW(string replacedFileName, string replacementFileName, string? backupFileName, uint flags, nint exclude, nint reserved);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformationByHandleW(SafeFileHandle file, char* volumeName, uint volumeNameSize, uint* serialNumber, uint* maximumComponentLength, uint* fileSystemFlags, char* fileSystemName, uint fileSystemNameSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, void* information, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceExW(string directoryName, ulong* freeBytesAvailableToCaller, ulong* totalNumberOfBytes, ulong* totalNumberOfFreeBytes);

    internal struct Information
    {
        public uint Attributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;

        public readonly long Size => ((long)FileSizeHigh << 32) | FileSizeLow;

        public readonly ulong FileIndex => ((ulong)FileIndexHigh << 32) | FileIndexLow;

        public readonly DateTime LastWriteUtc => DateTime.FromFileTimeUtc(((long)LastWriteTimeHigh << 32) | LastWriteTimeLow);
    }
}
