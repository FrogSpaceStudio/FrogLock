using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Vpk;

namespace FrogLock.PackageWorker.Jobs;

internal static class ExtractJob
{
    public static WorkerResult Run(ExtractRequest request) => InspectJob.Execute(request, keepVpks: true);

    internal static List<VpkSetReport> KeepCompleteSets(IReadOnlyList<VpkSet> sets, string outputDirectory)
    {
        var kept = 0;
        var reports = new List<VpkSetReport>();
        foreach (var set in sets)
        {
            reports.Add(set.IsComplete ? InspectJob.SetReport(set, Keep) : InspectJob.SetReport(set, _ => null));
        }

        return reports;

        string Keep(VpkMember member)
        {
            var name = $"{++kept:D5}.bin";
            File.Move(member.Spool!, Path.Combine(outputDirectory, name));
            return name;
        }
    }
}
