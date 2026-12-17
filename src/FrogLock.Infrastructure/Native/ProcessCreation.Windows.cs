using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static unsafe partial class ProcessCreation
{
    public static readonly SecurityIdentifier Restricted = new("S-1-5-12");

    private const uint ExtendedStartupInfoPresent = 0x0008_0000;
    private const uint CreateUnicodeEnvironment = 0x0000_0400;
    private const uint CreateSuspended = 0x0000_0004;

    private const uint DetachedProcess = 0x0000_0008;
    private const uint StartFlagsUseStdHandles = 0x0000_0100;

    private const nuint AttributeHandleList = 0x0002_0002;
    private const nuint AttributeSecurityCapabilities = 0x0002_0009;
    private const nuint AttributeJobList = 0x0002_000D;
    private const nuint AttributeChildProcessPolicy = 0x0002_000E;
    private const nuint AttributeAllApplicationPackagesPolicy = 0x0002_000F;

    private const uint ChildProcessRestricted = 0x01;
    private const uint AllApplicationPackagesOptOut = 0x01;
    private const int InsufficientBuffer = 122;
    private const int ErrorNoToken = 1008;

    private const uint TokenAssignPrimary = 0x0001;
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenImpersonate = 0x0004;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustDefault = 0x0080;
    private const uint DisableMaxPrivilege = 0x1;
    private const int SecurityImpersonation = 2;
    private const int TokenTypeImpersonation = 2;
    private const int TokenRestrictedSids = 11;
    private const int TokenIsAppContainer = 29;
    private const int TokenAppContainerSid = 31;
    private const uint Th32SnapThread = 0x0000_0004;
    private const uint ThreadQueryInformation = 0x0040;

    public static SafeProcessHandle CreateContained(
        string executable,
        string workingDirectory,
        string environmentBlock,
        SecurityIdentifier container,
        bool lessPrivileged,
        SafeKernelHandle job,
        SafeKernelHandle initialToken,
        SafeHandle standardInput,
        SafeHandle standardOutput,
        SafeHandle standardError)
    {
        using var restricted = RestrictedToken(Restricted);
        var (process, thread) = Launch(restricted, executable, workingDirectory, environmentBlock, container, lessPrivileged, job,
            [standardInput.DangerousGetHandle(), standardOutput.DangerousGetHandle(), standardError.DangerousGetHandle()]);
        using (thread)
        {
            try
            {
                var threadHandle = thread.DangerousGetHandle();
                Check(SetThreadToken(&threadHandle, initialToken));
                if (ResumeThread(thread) == uint.MaxValue)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
            catch
            {
                TerminateProcess(process, 1);
                process.Dispose();
                throw;
            }
        }

        return process;
    }

    public static SafeKernelHandle CreateInitialToken(string executable, string workingDirectory, string environmentBlock, SecurityIdentifier container,
        bool lessPrivileged, SafeKernelHandle helperJob)
    {
        using var sameAccess = RestrictedToken(
            WindowsIdentity.GetCurrent().User!, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), Restricted);
        var (helper, helperThread) = Launch(sameAccess, executable, workingDirectory, environmentBlock, container, lessPrivileged, helperJob, []);
        using (helper)
        using (helperThread)
        {
            try
            {
                Check(OpenProcessToken(helper.DangerousGetHandle(), TokenDuplicate | TokenQuery, out var helperToken));
                using (helperToken)
                {
                    Check(DuplicateTokenEx(helperToken, TokenImpersonate | TokenQuery, null, SecurityImpersonation, TokenTypeImpersonation, out var initial));
                    return initial;
                }
            }
            finally
            {
                TerminateProcess(helper, 0);
            }
        }
    }

    public static (bool AppContainer, SecurityIdentifier? Package, IReadOnlyList<SecurityIdentifier> Restricting) TokenOf(SafeProcessHandle process)
    {
        Check(OpenProcessToken(process.DangerousGetHandle(), TokenQuery, out var token));
        using (token)
        {
            var isAppContainer = QueryToken(token, TokenIsAppContainer);
            var package = QueryToken(token, TokenAppContainerSid);
            var restricting = QueryToken(token, TokenRestrictedSids);
            fixed (byte* flag = isAppContainer)
            fixed (byte* packageInformation = package)
            fixed (byte* groups = restricting)
            {
                var packageSid = *(nint*)packageInformation == 0 ? null : new SecurityIdentifier(*(nint*)packageInformation);
                var count = *(uint*)groups;
                var entries = (SidAndAttributes*)(groups + sizeof(nint));
                var sids = new List<SecurityIdentifier>();
                for (var i = 0; i < count; i++)
                {
                    sids.Add(new SecurityIdentifier((nint)entries[i].Sid));
                }

                return (*(uint*)flag != 0, packageSid, sids);
            }
        }
    }

    public static (int Threads, int Impersonating) ImpersonatingThreads(SafeProcessHandle process)
    {
        var processId = GetProcessId(process);
        using var snapshot = new SafeKernelHandle(CreateToolhelp32Snapshot(Th32SnapThread, 0));
        if (snapshot.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var entry = new ThreadEntry32 { Size = (uint)sizeof(ThreadEntry32) };
        var (threads, impersonating) = (0, 0);
        for (var more = Thread32First(snapshot, &entry); more; more = Thread32Next(snapshot, &entry))
        {
            if (entry.OwnerProcessId != processId)
            {
                continue;
            }

            threads++;
            using var thread = new SafeKernelHandle(OpenThread(ThreadQueryInformation, false, entry.ThreadId));
            if (thread.IsInvalid)
            {
                impersonating++;
                continue;
            }

            if (OpenThreadToken(thread, TokenQuery, openAsSelf: true, out var token))
            {
                token.Dispose();
                impersonating++;
            }
            else if (Marshal.GetLastPInvokeError() != ErrorNoToken)
            {
                impersonating++;
            }
        }

        return (threads, impersonating);
    }

    public static uint ExitCode(SafeProcessHandle process)
    {
        Check(GetExitCodeProcess(process, out var exitCode));
        return exitCode;
    }

    private static SafeKernelHandle RestrictedToken(params SecurityIdentifier[] restrictingSids)
    {
        Check(OpenProcessToken(GetCurrentProcess(), TokenDuplicate | TokenQuery | TokenAssignPrimary | TokenAdjustDefault, out var own));
        using (own)
        {
            var pinned = restrictingSids.Select(sid =>
            {
                var bytes = new byte[sid.BinaryLength];
                sid.GetBinaryForm(bytes, 0);
                return GCHandle.Alloc(bytes, GCHandleType.Pinned);
            }).ToList();
            try
            {
                var restricting = stackalloc SidAndAttributes[pinned.Count];
                for (var i = 0; i < pinned.Count; i++)
                {
                    restricting[i] = new SidAndAttributes { Sid = (byte*)pinned[i].AddrOfPinnedObject(), Attributes = 0 };
                }

                Check(CreateRestrictedToken(own, DisableMaxPrivilege, 0, null, 0, null, (uint)pinned.Count, restricting, out var restricted));
                return restricted;
            }
            finally
            {
                pinned.ForEach(handle => handle.Free());
            }
        }
    }

    private static (SafeProcessHandle Process, SafeKernelHandle Thread) Launch(
        SafeKernelHandle token,
        string executable,
        string workingDirectory,
        string environmentBlock,
        SecurityIdentifier container,
        bool lessPrivileged,
        SafeKernelHandle job,
        nint[] inheritedHandles)
    {
        var sid = new byte[container.BinaryLength];
        container.GetBinaryForm(sid, 0);
        var commandLine = $"\"{executable}\"\0".ToCharArray();
        var jobHandle = job.DangerousGetHandle();
        var inherits = inheritedHandles.Length > 0;
        var childPolicy = ChildProcessRestricted;
        var packagesPolicy = AllApplicationPackagesOptOut;
        var attributeCount = 3u + (inherits ? 1u : 0u) + (lessPrivileged ? 1u : 0u);

        nuint listSize = 0;
        if (InitializeProcThreadAttributeList(null, attributeCount, 0, &listSize) || Marshal.GetLastPInvokeError() != InsufficientBuffer)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var list = NativeMemory.Alloc(listSize);
        try
        {
            Check(InitializeProcThreadAttributeList(list, attributeCount, 0, &listSize));
            try
            {
                fixed (byte* sidPointer = sid)
                fixed (nint* inherited = inheritedHandles)
                fixed (char* application = executable)
                fixed (char* command = commandLine)
                fixed (char* environment = environmentBlock)
                fixed (char* directory = workingDirectory)
                {
                    var capabilities = new SecurityCapabilities { AppContainerSid = sidPointer };
                    Update(list, AttributeSecurityCapabilities, &capabilities, (nuint)sizeof(SecurityCapabilities));
                    Update(list, AttributeJobList, &jobHandle, (nuint)sizeof(nint));
                    Update(list, AttributeChildProcessPolicy, &childPolicy, sizeof(uint));
                    if (inherits)
                    {
                        Update(list, AttributeHandleList, inherited, (nuint)(inheritedHandles.Length * sizeof(nint)));
                    }

                    if (lessPrivileged)
                    {
                        Update(list, AttributeAllApplicationPackagesPolicy, &packagesPolicy, sizeof(uint));
                    }

                    var startup = new StartupInfoEx
                    {
                        StartupInfo = new StartupInfo
                        {
                            Size = (uint)sizeof(StartupInfoEx),
                            Flags = inherits ? StartFlagsUseStdHandles : 0,
                            StandardInput = inherits ? inherited[0] : 0,
                            StandardOutput = inherits ? inherited[1] : 0,
                            StandardError = inherits ? inherited[2] : 0,
                        },
                        AttributeList = list,
                    };

                    ProcessInformation created;
                    Check(CreateProcessAsUserW(
                        token,
                        application,
                        command,
                        null,
                        null,
                        inherits,
                        ExtendedStartupInfoPresent | CreateUnicodeEnvironment | DetachedProcess | CreateSuspended,
                        environment,
                        directory,
                        &startup,
                        &created));

                    return (new SafeProcessHandle(created.Process, ownsHandle: true), new SafeKernelHandle(created.Thread));
                }
            }
            finally
            {
                DeleteProcThreadAttributeList(list);
            }
        }
        finally
        {
            NativeMemory.Free(list);
        }
    }

    private static byte[] QueryToken(SafeKernelHandle token, int informationClass)
    {
        GetTokenInformation(token, informationClass, null, 0, out var needed);
        var buffer = new byte[Math.Max(needed, 16)];
        fixed (byte* pointer = buffer)
        {
            Check(GetTokenInformation(token, informationClass, pointer, (uint)buffer.Length, out _));
        }

        return buffer;
    }

    private static void Update(void* list, nuint attribute, void* value, nuint size) =>
        Check(UpdateProcThreadAttribute(list, 0, attribute, value, size, null, null));

    private static void Check(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(void* list, uint attributeCount, uint flags, nuint* size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(void* list, uint flags, nuint attribute, void* value, nuint size, void* previousValue, nuint* returnSize);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(void* list);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessAsUserW(
        SafeKernelHandle token,
        char* applicationName,
        char* commandLine,
        void* processAttributes,
        void* threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags,
        char* environment,
        char* currentDirectory,
        StartupInfoEx* startupInfo,
        ProcessInformation* processInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetProcessId(SafeProcessHandle process);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint desiredAccess, out SafeKernelHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(SafeKernelHandle existing, uint flags, uint disableSidCount, SidAndAttributes* sidsToDisable,
        uint deletePrivilegeCount, void* privilegesToDelete, uint restrictedSidCount, SidAndAttributes* sidsToRestrict, out SafeKernelHandle newToken);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateTokenEx(SafeKernelHandle existing, uint desiredAccess, void* attributes, int impersonationLevel, int tokenType,
        out SafeKernelHandle newToken);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(SafeKernelHandle token, int informationClass, void* information, uint length, out uint returnLength);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadToken(nint* thread, SafeKernelHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenThreadToken(SafeKernelHandle thread, uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool openAsSelf, out SafeKernelHandle token);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint ResumeThread(SafeKernelHandle thread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Thread32First(SafeKernelHandle snapshot, ThreadEntry32* entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Thread32Next(SafeKernelHandle snapshot, ThreadEntry32* entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenThread(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint threadId);

    private struct SidAndAttributes
    {
        public byte* Sid;
        public uint Attributes;
    }

    private struct ThreadEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ThreadId;
        public uint OwnerProcessId;
        public int BasePriority;
        public int DeltaPriority;
        public uint Flags;
    }

    private struct SecurityCapabilities
    {
        public byte* AppContainerSid;
        public nint Capabilities;
        public uint CapabilityCount;
        public uint Reserved;
    }

    private struct StartupInfo
    {
        public uint Size;
        public char* Reserved;
        public char* Desktop;
        public char* Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2Size;
        public byte* Reserved2;
        public nint StandardInput;
        public nint StandardOutput;
        public nint StandardError;
    }

    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public void* AttributeList;
    }

    private struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }
}
