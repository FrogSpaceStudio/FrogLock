using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static partial class BackgroundProcess
{
    private const uint AnyProcess = uint.MaxValue;

    public static void TrimWorkingSet() => SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);

    public static void YieldForeground() => AllowSetForegroundWindow(AnyProcess);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
