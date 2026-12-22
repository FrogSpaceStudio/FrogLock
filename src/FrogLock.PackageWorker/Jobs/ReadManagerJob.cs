using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.PackageWorker.Managers;

namespace FrogLock.PackageWorker.Jobs;

internal static class ReadManagerJob
{
    public static WorkerResult Run(ReadManagerRequest request)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(Read(request), IpcJsonContext.Default.ManagerReport);
            if (bytes.Length > IpcProtocol.MaxPackageReportBytes)
            {
                bytes = JsonSerializer.SerializeToUtf8Bytes(Stopped(ManagerVerdict.TooMuch), IpcJsonContext.Default.ManagerReport);
            }

            using var file = new FileStream(Path.Combine(request.OutputDirectory, InspectJob.ResultFileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(bytes);
            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Completed };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = "io-error" };
        }
    }

    internal static ManagerReport Read(ReadManagerRequest request)
    {
        if (request.Inputs.Count > ManagerLimits.MaxInputs || request.Inputs.Any(input => new FileInfo(input.File).Length > ManagerLimits.MaxInputBytes))
        {
            return Stopped(ManagerVerdict.TooMuch);
        }

        var state = Json(request, ManagerRoles.State);
        var report = request.Format switch
        {
            ManagerFormat.DeadlockModManager => DeadlockModManagerReader.Read(state, [.. request.Inputs
                .Where(input => input.Role.StartsWith(ManagerRoles.ManifestPrefix, StringComparison.Ordinal))
                .Select(input => (input.Role[ManagerRoles.ManifestPrefix.Length..], ManagerJson.Parse(File.ReadAllBytes(input.File))))]),
            ManagerFormat.Grimoire => GrimoireReader.Read(state, Json(request, ManagerRoles.Profiles)),
            ManagerFormat.Hideout => HideoutReader.Read(state, request.GameRoot),
            _ => null,
        };
        return report is null ? Stopped(ManagerVerdict.NotUnderstood) : Fits(report) ? report : Stopped(ManagerVerdict.TooMuch);
    }

    private static bool Fits(ManagerReport report) =>
        report.Mods.Count <= ManagerLimits.MaxMods
        && report.Profiles.Count <= ManagerLimits.MaxProfiles
        && report.Mods.All(mod => mod.Key.Length <= ManagerLimits.MaxPath
            && mod.Files.Count <= ManagerLimits.MaxFilesPerMod
            && mod.Files.All(file => file.Paths.Count <= ManagerLimits.MaxPathsPerFile));

    private static JsonElement? Json(ReadManagerRequest request, string role) =>
        request.Inputs.FirstOrDefault(input => input.Role == role) is { } input ? ManagerJson.Parse(File.ReadAllBytes(input.File)) : null;

    private static ManagerReport Stopped(ManagerVerdict verdict) => new() { Verdict = verdict, Mods = [], Profiles = [] };
}
