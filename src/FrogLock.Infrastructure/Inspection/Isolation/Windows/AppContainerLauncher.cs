using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using FrogLock.Infrastructure.Native;
using Microsoft.Win32.SafeHandles;

namespace FrogLock.Infrastructure.Inspection.Isolation.Windows;

internal sealed record WorkerLaunch(string Executable, SecurityIdentifier Container, bool LessPrivileged, long MemoryLimitBytes, bool Media = false,
    bool DropInitialToken = true);

internal enum WorkerExitKind
{
    LaunchFailed,
    LimitsNotVerified,
    Completed,
    FailedExitCode,
    KilledByTimeout,
    KilledByMemoryLimit,
}

internal sealed record WorkerExit(WorkerExitKind Kind, uint ExitCode, uint ActiveProcesses, string Detail);

[SupportedOSPlatform("windows")]
internal static class AppContainerLauncher
{
    public const uint RequiredLimits =
        JobObject.LimitActiveProcess | JobObject.LimitJobMemory | JobObject.LimitDieOnUnhandledException | JobObject.LimitKillOnJobClose;

    private static readonly TimeSpan _dropDeadline = TimeSpan.FromSeconds(5);

    private static readonly ConcurrentDictionary<string, SafeKernelHandle> _initialTokens = new(StringComparer.Ordinal);

    public static bool TryStart(WorkerLaunch launch, [NotNullWhen(true)] out ContainedWorker? worker, [NotNullWhen(false)] out WorkerExit? failure)
    {
        worker = null;
        SafeKernelHandle? job = null;
        SafeKernelHandle? port = null;
        try
        {
            job = JobObject.Create();
            port = JobObject.CreateCompletionPort();
            JobObject.AssociateCompletionPort(job, port);
            JobObject.SetLimits(job, RequiredLimits, activeProcessLimit: 1, (ulong)launch.MemoryLimitBytes);
        }
        catch (Win32Exception exception)
        {
            job?.Dispose();
            port?.Dispose();
            failure = new WorkerExit(WorkerExitKind.LimitsNotVerified, 0, 0, $"Job Object: {exception.NativeErrorCode} {exception.Message}");
            return false;
        }

        var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        var error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        SafeProcessHandle process;
        try
        {
            var directory = Path.GetDirectoryName(launch.Executable)!;
            var environment = EnvironmentBlock(launch);
            var initial = _initialTokens.GetOrAdd(
                $"{launch.Container.Value}|{launch.LessPrivileged}|{launch.Executable}",
                _ =>
                {
                    using var helperJob = JobObject.Create();
                    JobObject.SetLimits(helperJob, JobObject.LimitActiveProcess | JobObject.LimitKillOnJobClose, activeProcessLimit: 1, jobMemoryLimitBytes: 0);
                    return ProcessCreation.CreateInitialToken(launch.Executable, directory, environment, launch.Container, launch.LessPrivileged, helperJob);
                });
            process = ProcessCreation.CreateContained(
                launch.Executable,
                directory,
                environment,
                launch.Container,
                launch.LessPrivileged,
                job,
                initial,
                input.ClientSafePipeHandle,
                output.ClientSafePipeHandle,
                error.ClientSafePipeHandle);
        }
        catch (Win32Exception exception)
        {
            input.Dispose();
            output.Dispose();
            error.Dispose();
            job.Dispose();
            port.Dispose();
            failure = new WorkerExit(WorkerExitKind.LaunchFailed, 0, 0, $"CreateProcessAsUserW: {exception.NativeErrorCode} {exception.Message}");
            return false;
        }
        finally
        {
            input.DisposeLocalCopyOfClientHandle();
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
        }

        var started = new ContainedWorker(job, port, process, input, output, error);
        string? notVerified;
        try
        {
            var limits = JobObject.QueryLimits(job);
            var inJob = JobObject.Contains(job, process);
            notVerified = limits.BasicLimitInformation.LimitFlags != RequiredLimits
                || limits.BasicLimitInformation.ActiveProcessLimit != 1
                || limits.JobMemoryLimit != (nuint)launch.MemoryLimitBytes
                || !inJob
                ? $"QueryInformationJobObject: flags=0x{limits.BasicLimitInformation.LimitFlags:X} procesos={limits.BasicLimitInformation.ActiveProcessLimit} memoria={limits.JobMemoryLimit} enJob={inJob}"
                : TokenNotVerified(process, launch);
        }
        catch (Win32Exception exception)
        {
            notVerified = $"Comprobación de límites: {exception.NativeErrorCode} {exception.Message}";
        }

        if (notVerified is not null)
        {
            started.Dispose();
            failure = new WorkerExit(WorkerExitKind.LimitsNotVerified, 0, 0, notVerified);
            return false;
        }

        worker = started;
        failure = null;
        return true;
    }

    private static string? TokenNotVerified(SafeProcessHandle process, WorkerLaunch launch)
    {
        var (appContainer, package, restricting) = ProcessCreation.TokenOf(process);
        if (!appContainer || package != launch.Container || restricting is not [var only] || only != ProcessCreation.Restricted)
        {
            return $"Token del worker: AppContainer={appContainer} contenedor={package} restricción=[{string.Join(", ", restricting)}]";
        }

        var waited = Stopwatch.StartNew();
        var (threads, impersonating) = ProcessCreation.ImpersonatingThreads(process);
        while (impersonating != 0 && waited.Elapsed < _dropDeadline)
        {
            Thread.Sleep(10);
            (threads, impersonating) = ProcessCreation.ImpersonatingThreads(process);
        }

        return threads == 0 || impersonating != 0
            ? $"Token inicial sin soltar: {impersonating} de {threads} hilos suplantan otro token tras {waited.ElapsedMilliseconds} ms"
            : null;
    }

    private static string EnvironmentBlock(WorkerLaunch launch)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTNET_EnableDiagnostics"] = "0",
            ["DOTNET_GCHeapHardLimit"] = $"0x{launch.MemoryLimitBytes / 4 * 3:X}",
            ["FROGLOCK_INITIAL_TOKEN"] = !launch.DropInitialToken ? "" : launch.Media ? "drop-media" : "drop",
            ["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        var block = new StringBuilder();
        foreach (var (name, value) in variables)
        {
            block.Append(name).Append('=').Append(value).Append('\0');
        }

        return block.Append('\0').ToString();
    }
}

[SupportedOSPlatform("windows")]
internal sealed class ContainedWorker : IDisposable
{
    private const uint SliceMilliseconds = 100;
    private const uint KilledExitCode = 1;
    private const int StandardErrorLimit = 16 * 1024;
    private static readonly TimeSpan _killGrace = TimeSpan.FromSeconds(5);

    private readonly SafeKernelHandle _job;
    private readonly SafeKernelHandle _port;
    private readonly SafeProcessHandle _process;
    private readonly AnonymousPipeServerStream _input;
    private readonly AnonymousPipeServerStream _output;
    private readonly AnonymousPipeServerStream _error;
    private readonly Task<string> _standardError;

    public ContainedWorker(
        SafeKernelHandle job,
        SafeKernelHandle port,
        SafeProcessHandle process,
        AnonymousPipeServerStream input,
        AnonymousPipeServerStream output,
        AnonymousPipeServerStream error)
    {
        _job = job;
        _port = port;
        _process = process;
        _input = input;
        _output = output;
        _error = error;
        _standardError = Task.Run(() => DrainAsync(error));
    }

    public SafeProcessHandle Process => _process;

    public Stream Input => _input;

    public Stream Output => _output;

    public WorkerExit WaitForExit(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var killedAt = 0L;
        WorkerExitKind? killedAs = null;
        while (true)
        {
            if (JobObject.TryDequeueMessage(_port, SliceMilliseconds, out var message))
            {
                if (message is JobObject.MessageJobMemoryLimit or JobObject.MessageProcessMemoryLimit && killedAs is null)
                {
                    Kill(WorkerExitKind.KilledByMemoryLimit);
                }
                else if (message == JobObject.MessageActiveProcessZero)
                {
                    break;
                }

                continue;
            }

            if (JobObject.ActiveProcesses(_job) == 0)
            {
                break;
            }

            if (killedAs is null && (cancellationToken.IsCancellationRequested || Stopwatch.GetElapsedTime(started) >= timeout))
            {
                Kill(WorkerExitKind.KilledByTimeout);
            }
            else if (killedAs is not null && Stopwatch.GetElapsedTime(killedAt) >= _killGrace)
            {
                break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var exitCode = ProcessCreation.ExitCode(_process);
        var kind = killedAs ?? (exitCode == 0 ? WorkerExitKind.Completed : WorkerExitKind.FailedExitCode);
        return new WorkerExit(kind, exitCode, JobObject.ActiveProcesses(_job), "");

        void Kill(WorkerExitKind kind)
        {
            JobObject.Terminate(_job, KilledExitCode);
            killedAs = kind;
            killedAt = Stopwatch.GetTimestamp();
        }
    }

    public async Task<string> StandardErrorAsync(TimeSpan grace)
    {
        try
        {
            return await _standardError.WaitAsync(grace).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return "";
        }
    }

    public void Dispose()
    {
        if (!_job.IsClosed && JobObject.ActiveProcesses(_job) > 0)
        {
            JobObject.Terminate(_job, KilledExitCode);
        }

        _input.Dispose();
        _output.Dispose();
        _error.Dispose();
        _process.Dispose();
        _port.Dispose();
        _job.Dispose();
    }

    private static async Task<string> DrainAsync(Stream error)
    {
        var kept = new byte[StandardErrorLimit];
        var discard = new byte[4096];
        var length = 0;
        try
        {
            while (true)
            {
                var read = length < kept.Length
                    ? await error.ReadAsync(kept.AsMemory(length)).ConfigureAwait(false)
                    : await error.ReadAsync(discard).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (length < kept.Length)
                {
                    length += read;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
        }

        return Encoding.UTF8.GetString(kept, 0, length);
    }
}
