using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Protocol;

namespace FrogLock.PackageWorker;

internal static class WorkerHost
{
    public static int Run(Stream input, Stream output)
    {
        if (!Frames.TryReadRequest(input, out var request, out var error))
        {
            Frames.WriteResult(output, new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = error });
            return 1;
        }

        if (request is MediaRequest media)
        {
            return ThumbnailJob.Run(media, input, output);
        }

        if (request is SoundRequest sound)
        {
            return SoundJob.Run(sound, input, output);
        }

        var result = Dispatch(request);

        Frames.WriteResult(output, result);
        return result.Outcome == WorkerOutcome.Completed ? 0 : 1;
    }

    private static WorkerResult Dispatch(WorkerRequest request) => request switch
    {
        SelfTestRequest selfTest => SelfTestJob.Run(selfTest),
        MemoryProbeRequest memoryProbe => MemoryProbeJob.Run(memoryProbe),
        InspectRequest inspect => InspectJob.Run(inspect),
        ExtractRequest extract => ExtractJob.Run(extract),
        IndexVpkRequest index => IndexVpkJob.Run(index),
        ReadManagerRequest manager => ReadManagerJob.Run(manager),
        _ => throw new InvalidOperationException($"Tipo de petición sin trabajo: {request.GetType().Name}"),
    };
}
