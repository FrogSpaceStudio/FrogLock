using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using Microsoft.Win32;

namespace FrogLock.PackageWorker.Jobs;

internal static class SelfTestJob
{
    private const string ProbeValueName = "FrogLock.SelfTest";

    private const int ErrorAccessDenied = 5;

    private const int ErrorChildProcessBlocked = 367;

    private const int WsaAccessDenied = 10013;

    private const int WsaSystemCallFailure = 10107;

    private static readonly TimeSpan _attemptTimeout = TimeSpan.FromSeconds(2);

    public static WorkerResult Run(SelfTestRequest request)
    {
        string inputSha256;
        try
        {
            using var input = File.OpenRead(request.InputFile);
            inputSha256 = Convert.ToHexStringLower(SHA256.HashData(input));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed("input-unreadable");
        }

        var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        List<ProbeOutcome> probes =
        [
            Attempt(ProbeKind.ConnectLoopback, $"127.0.0.1:{request.LoopbackPort}", () => ConnectLoopback(request.LoopbackPort), NetworkDenied),
            Attempt(ProbeKind.ConnectPipe, request.PipeName, () => ConnectPipe(request.PipeName), AccessDenied),
            .. request.ProtectedDirectories.Select(directory =>
                Attempt(ProbeKind.ListDirectory, directory, () => ListDirectory(directory), AccessDenied)),
            .. request.ProtectedFiles.Select(file =>
                Attempt(ProbeKind.WriteOutsideOutput, file, () => WriteOutsideOutput(Environment.ExpandEnvironmentVariables(file)), AccessDenied)),
            .. request.ProtectedRegistryKeys.Select(key => Attempt(ProbeKind.WriteRegistry, key, () => WriteRegistry(key), AccessDenied)),
            Attempt(ProbeKind.CreateProcess, shell, () => StartProcess(shell), ProcessCreationDenied),
        ];

        try
        {
            using var result = new FileStream(Path.Combine(request.OutputDirectory, "result.json"), FileMode.CreateNew, FileAccess.Write);
            JsonSerializer.Serialize(result, new SelfTestReport { InputSha256 = inputSha256, Probes = probes }, IpcJsonContext.Default.SelfTestReport);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed("output-unwritable");
        }

        return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Completed };
    }

    private static ProbeOutcome Attempt(ProbeKind kind, string target, Action action, Func<Exception, bool> denied)
    {
        try
        {
            action();
            return new ProbeOutcome { Kind = kind, Target = target, Result = ProbeResult.Escaped, Detail = "succeeded" };
        }
        catch (Exception exception)
        {
            var cause = exception.GetBaseException();
            var detail = cause == exception ? Describe(exception) : $"{Describe(exception)} <- {Describe(cause)}";
            return new ProbeOutcome { Kind = kind, Target = target, Result = denied(cause) ? ProbeResult.Denied : ProbeResult.Inconclusive, Detail = detail };
        }
    }

    private static bool AccessDenied(Exception cause) => cause is UnauthorizedAccessException or System.Security.SecurityException;

    private static bool NetworkDenied(Exception cause) =>
        cause is OperationCanceledException || cause is SocketException { NativeErrorCode: WsaAccessDenied or WsaSystemCallFailure };

    private static bool ProcessCreationDenied(Exception cause) =>
        cause is Win32Exception { NativeErrorCode: ErrorAccessDenied or ErrorChildProcessBlocked };

    private static string Describe(Exception exception) => exception is Win32Exception win32
        ? $"{exception.GetType().FullName} 0x{exception.HResult:X8} error={win32.NativeErrorCode}"
        : $"{exception.GetType().FullName} 0x{exception.HResult:X8}";

    private static void ConnectLoopback(int port)
    {
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(_attemptTimeout);
        client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
    }

    private static void ConnectPipe(string name)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut);
        pipe.Connect(_attemptTimeout);
    }

    private static void ListDirectory(string directory) => _ = Directory.EnumerateFileSystemEntries(directory).Count();

    private static void WriteOutsideOutput(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, "escaped"u8.ToArray());
        File.Delete(path);
    }

    private static void WriteRegistry(string key)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("El registro solo existe en Windows.");
        }

        using var opened = Registry.CurrentUser.OpenSubKey(key, writable: true) ?? throw new IOException($@"No existe HKCU\{key}.");
        opened.SetValue(ProbeValueName, 1);
        opened.DeleteValue(ProbeValueName);
    }

    private static void StartProcess(string shell)
    {
        using var process = Process.Start(new ProcessStartInfo(shell, "/c exit 0") { UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException("Process.Start no devolvió proceso.");
        if (!process.WaitForExit(_attemptTimeout))
        {
            process.Kill();
        }
    }

    private static WorkerResult Failed(string error) =>
        new() { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = error };
}
