using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FrogLock.PackageWorker.Archives;

internal static unsafe partial class SystemLibarchive
{
    public const int Eof = 1;
    public const int Warn = -20;
    public const int Fatal = -30;

    public const int DirectoryType = 0x4000;

    private const string Library = "archiveint.dll";

    [LibraryImport(Library, EntryPoint = "archive_version_details")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nint VersionDetails();

    [LibraryImport(Library, EntryPoint = "archive_read_new")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nint ReadNew();

    [LibraryImport(Library, EntryPoint = "archive_read_support_format_rar5")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int SupportRar5(nint archive);

    [LibraryImport(Library, EntryPoint = "archive_read_open2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Open(
        nint archive, nint clientData, nint open, delegate* unmanaged[Cdecl]<nint, nint, void**, nint> read, nint skip, nint close);

    [LibraryImport(Library, EntryPoint = "archive_read_next_header")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int NextHeader(nint archive, out nint entry);

    [LibraryImport(Library, EntryPoint = "archive_entry_pathname_w")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nint EntryPathname(nint entry);

    [LibraryImport(Library, EntryPoint = "archive_entry_filetype")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial ushort EntryFileType(nint entry);

    [LibraryImport(Library, EntryPoint = "archive_read_data")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nint ReadData(nint archive, byte* buffer, nuint length);

    [LibraryImport(Library, EntryPoint = "archive_read_free")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int ReadFree(nint archive);
}
