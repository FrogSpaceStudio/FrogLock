using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static unsafe partial class ProcessImage
{
    private const uint QueryLimitedInformation = 0x1000;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;

    public static string? Of(int processId)
    {
        using var process = OpenProcess(QueryLimitedInformation, inheritHandle: false, (uint)processId);
        if (process.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return error == ErrorInvalidParameter ? null : throw new Win32Exception(error, $"OpenProcess {processId}");
        }

        for (var capacity = 260; ; capacity *= 2)
        {
            var buffer = new char[capacity];
            var length = (uint)capacity;
            fixed (char* name = buffer)
            {
                if (QueryFullProcessImageNameW(process, 0, name, &length))
                {
                    return new string(buffer, 0, (int)length);
                }
            }

            var error = Marshal.GetLastPInvokeError();
            if (error != ErrorInsufficientBuffer || capacity >= short.MaxValue)
            {
                throw new Win32Exception(error, $"QueryFullProcessImageNameW {processId}");
            }
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeKernelHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(SafeKernelHandle process, uint flags, char* exeName, uint* size);
}
