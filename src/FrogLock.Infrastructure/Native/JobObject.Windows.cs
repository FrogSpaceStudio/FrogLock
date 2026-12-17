using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static unsafe partial class JobObject
{
    public const uint LimitActiveProcess = 0x0000_0008;
    public const uint LimitJobMemory = 0x0000_0200;
    public const uint LimitDieOnUnhandledException = 0x0000_0400;
    public const uint LimitKillOnJobClose = 0x0000_2000;

    public const uint MessageActiveProcessZero = 4;
    public const uint MessageProcessMemoryLimit = 9;
    public const uint MessageJobMemoryLimit = 10;

    private const int BasicAccountingInformationClass = 1;
    private const int AssociateCompletionPortInformationClass = 7;
    private const int ExtendedLimitInformationClass = 9;
    private const int WaitTimeout = 258;

    public static SafeKernelHandle Create()
    {
        var job = CreateJobObjectW(0, 0);
        return job.IsInvalid ? throw LastError() : job;
    }

    public static SafeKernelHandle CreateCompletionPort()
    {
        var port = CreateIoCompletionPort(-1, 0, 0, 1);
        return port == 0 ? throw LastError() : new SafeKernelHandle(port);
    }

    public static void AssociateCompletionPort(SafeKernelHandle job, SafeKernelHandle port)
    {
        var association = new AssociateCompletionPortInformation { CompletionKey = 1, CompletionPort = port.DangerousGetHandle() };
        Check(SetInformationJobObject(job, AssociateCompletionPortInformationClass, &association, (uint)sizeof(AssociateCompletionPortInformation)));
    }

    public static void SetLimits(SafeKernelHandle job, uint limitFlags, uint activeProcessLimit, ulong jobMemoryLimitBytes)
    {
        var limits = new ExtendedLimitInformation
        {
            BasicLimitInformation = new BasicLimitInformation { LimitFlags = limitFlags, ActiveProcessLimit = activeProcessLimit },
            JobMemoryLimit = (nuint)jobMemoryLimitBytes,
        };
        Check(SetInformationJobObject(job, ExtendedLimitInformationClass, &limits, (uint)sizeof(ExtendedLimitInformation)));
    }

    public static ExtendedLimitInformation QueryLimits(SafeKernelHandle job)
    {
        ExtendedLimitInformation limits;
        Check(QueryInformationJobObject(job, ExtendedLimitInformationClass, &limits, (uint)sizeof(ExtendedLimitInformation), null));
        return limits;
    }

    public static uint ActiveProcesses(SafeKernelHandle job)
    {
        BasicAccountingInformation accounting;
        Check(QueryInformationJobObject(job, BasicAccountingInformationClass, &accounting, (uint)sizeof(BasicAccountingInformation), null));
        return accounting.ActiveProcesses;
    }

    public static bool Contains(SafeKernelHandle job, SafeProcessHandle process)
    {
        Check(IsProcessInJob(process, job, out var result));
        return result;
    }

    public static void Terminate(SafeKernelHandle job, uint exitCode) => Check(TerminateJobObject(job, exitCode));

    public static bool TryDequeueMessage(SafeKernelHandle port, uint timeoutMilliseconds, out uint message)
    {
        if (GetQueuedCompletionStatus(port, out message, out _, out _, timeoutMilliseconds))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        return error == WaitTimeout ? false : throw new Win32Exception(error);
    }

    private static void Check(bool succeeded)
    {
        if (!succeeded)
        {
            throw LastError();
        }
    }

    private static Win32Exception LastError() => new(Marshal.GetLastPInvokeError());

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeKernelHandle CreateJobObjectW(nint securityAttributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeKernelHandle job, int informationClass, void* information, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeKernelHandle job, int informationClass, void* information, uint length, uint* returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeKernelHandle job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(SafeProcessHandle process, SafeKernelHandle job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateIoCompletionPort(nint fileHandle, nint existingCompletionPort, nuint completionKey, uint numberOfConcurrentThreads);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetQueuedCompletionStatus(SafeKernelHandle port, out uint numberOfBytes, out nuint completionKey, out nint overlapped, uint milliseconds);

    internal struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    internal struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    internal struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    private struct BasicAccountingInformation
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodTotalUserTime;
        public long ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TotalTerminatedProcesses;
    }

    private struct AssociateCompletionPortInformation
    {
        public nint CompletionKey;
        public nint CompletionPort;
    }
}
