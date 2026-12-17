using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static partial class AppContainer
{
    private const int AlreadyExists = unchecked((int)0x800700B7);
    private const int InvalidArgument = unchecked((int)0x80070057);

    public static SecurityIdentifier CreateOrOpenProfile(string name)
    {
        var result = CreateAppContainerProfile(name, name, name, 0, 0, out var sid);
        if (result == AlreadyExists)
        {
            result = DeriveAppContainerSidFromAppContainerName(name, out sid);
        }

        Marshal.ThrowExceptionForHR(result);
        try
        {
            return new SecurityIdentifier(sid);
        }
        finally
        {
            _ = FreeSid(sid);
        }
    }

    public static void DeleteProfile(string name)
    {
        var result = DeleteAppContainerProfile(name);
        if (result != InvalidArgument)
        {
            Marshal.ThrowExceptionForHR(result);
        }
    }

    public static string FolderPath(SecurityIdentifier container)
    {
        Marshal.ThrowExceptionForHR(GetAppContainerFolderPath(container.Value, out var path));
        try
        {
            return Marshal.PtrToStringUni(path)!;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateAppContainerProfile(string name, string displayName, string description, nint capabilities, uint capabilityCount, out nint sid);

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DeriveAppContainerSidFromAppContainerName(string name, out nint sid);

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DeleteAppContainerProfile(string name);

    [LibraryImport("userenv.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetAppContainerFolderPath(string appContainerSid, out nint path);

    [LibraryImport("advapi32.dll")]
    private static partial nint FreeSid(nint sid);
}
