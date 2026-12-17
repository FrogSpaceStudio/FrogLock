using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;

namespace FrogLock.Infrastructure.Inspection;

internal static class SelfTestReportFile
{
    public const string FileName = "result.json";

    public static SelfTestReport? Read(SelfTestRequest request, out string problem)
    {
        var entries = new DirectoryInfo(request.OutputDirectory).GetFileSystemInfos();
        if (entries is not [FileInfo file] || file.Name != FileName)
        {
            problem = $"out contiene {entries.Length} entradas; se esperaba solo {FileName}";
            return null;
        }

        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            problem = $"{FileName} es un punto de reanálisis";
            return null;
        }

        byte[] bytes;
        using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (stream.Length > IpcProtocol.MaxJobMessageBytes)
            {
                problem = $"{FileName} ocupa {stream.Length} bytes";
                return null;
            }

            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }

        SelfTestReport? report;
        try
        {
            report = JsonSerializer.Deserialize(bytes, IpcJsonContext.Default.SelfTestReport);
        }
        catch (JsonException exception)
        {
            problem = $"{FileName} no cumple el esquema: {exception.Message}";
            return null;
        }

        if (report is null || !report.Probes.All(probe => Enum.IsDefined(probe.Kind)))
        {
            problem = $"{FileName} vacío o con un tipo de intento no definido";
            return null;
        }

        if (!report.Probes.Select(probe => (probe.Kind, probe.Target)).SequenceEqual(ExpectedProbes(request)))
        {
            problem = $"{FileName} no responde a los intentos pedidos";
            return null;
        }

        problem = "";
        return report;
    }

    private static IEnumerable<(ProbeKind Kind, string Target)> ExpectedProbes(SelfTestRequest request)
    {
        yield return (ProbeKind.ConnectLoopback, $"127.0.0.1:{request.LoopbackPort}");
        yield return (ProbeKind.ConnectPipe, request.PipeName);
        foreach (var directory in request.ProtectedDirectories)
        {
            yield return (ProbeKind.ListDirectory, directory);
        }

        foreach (var file in request.ProtectedFiles)
        {
            yield return (ProbeKind.WriteOutsideOutput, file);
        }

        foreach (var key in request.ProtectedRegistryKeys)
        {
            yield return (ProbeKind.WriteRegistry, key);
        }

        yield return (ProbeKind.CreateProcess, Path.Combine(Environment.SystemDirectory, "cmd.exe"));
    }
}
