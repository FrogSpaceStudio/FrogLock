using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.PackageWorker.Archives;
using FrogLock.PackageWorker.Limits;
using FrogLock.PackageWorker.Vpk;

namespace FrogLock.PackageWorker.Jobs;

internal static class IndexVpkJob
{
    public static WorkerResult Run(IndexVpkRequest request)
    {
        if (ExtractionBudget.TryCreate(request.Limits, out var error) is not { } budget)
        {
            return Failed(error);
        }

        try
        {
            var report = Index(request.InputFile, budget);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(report, IpcJsonContext.Default.VpkIndexReport);
            if (bytes.Length > IpcProtocol.MaxPackageReportBytes)
            {
                bytes = JsonSerializer.SerializeToUtf8Bytes(Stopped(PackageVerdict.Incomplete, ProblemKind.ReportTooLarge), IpcJsonContext.Default.VpkIndexReport);
            }

            using var file = new FileStream(Path.Combine(request.OutputDirectory, InspectJob.ResultFileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(bytes);
            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Completed };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed("io-error");
        }
    }

    private static VpkIndexReport Index(string inputFile, ExtractionBudget budget)
    {
        try
        {
            using (var input = new FileStream(inputFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                budget.CountInput(input.Length);
                var head = new byte[MemberKinds.HeadBytes];
                if (MemberKinds.Detect(head.AsSpan(0, input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)), "") != MemberKind.Vpk)
                {
                    return Stopped(PackageVerdict.Rejected, ProblemKind.UnknownFormat);
                }
            }

            var listing = VpkLister.List(new FileStream(inputFile, FileMode.Open, FileAccess.Read, FileShare.Read), [], budget);
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            var entries = new List<VpkIndexEntry>(listing.Files.Count);
            foreach (var file in listing.Files)
            {
                if (EntryNamePolicy.Check(file.Path, budget.Limits) is { } problem)
                {
                    return Stopped(PackageVerdict.Rejected, problem);
                }

                if (!seen.TryAdd(EntryNamePolicy.CollisionKey(file.Path), file.Path))
                {
                    return Stopped(PackageVerdict.Rejected, seen[EntryNamePolicy.CollisionKey(file.Path)] == file.Path ? ProblemKind.Duplicate : ProblemKind.Collision);
                }

                entries.Add(new VpkIndexEntry { Path = file.Path, Crc32 = file.Crc32, Bytes = file.Bytes });
            }

            entries.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
            return new VpkIndexReport { PolicyVersion = InspectJob.PolicyVersion, Verdict = PackageVerdict.Completed, Problems = [], Entries = entries };
        }
        catch (PackageStopException stop)
        {
            return Stopped(stop.Verdict, stop.Problems[0].Kind);
        }
    }

    private static VpkIndexReport Stopped(PackageVerdict verdict, ProblemKind problem) => new()
    {
        PolicyVersion = InspectJob.PolicyVersion,
        Verdict = verdict,
        Problems = [PackageStopException.Problem(problem, [])],
        Entries = [],
    };

    private static WorkerResult Failed(string error) =>
        new() { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = error };
}
