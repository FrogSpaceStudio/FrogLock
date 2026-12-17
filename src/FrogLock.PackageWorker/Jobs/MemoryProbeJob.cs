using System.Runtime.InteropServices;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Jobs;

internal static class MemoryProbeJob
{
    private const int BlockBytes = 16 << 20;
    private const int PageBytes = 4096;

    public static WorkerResult Run(MemoryProbeRequest request)
    {
        var blocks = new List<nint>();
        try
        {
            for (long reserved = 0; reserved < request.Bytes; reserved += BlockBytes)
            {
                var block = Marshal.AllocHGlobal(BlockBytes);
                blocks.Add(block);
                for (var offset = 0; offset < BlockBytes; offset += PageBytes)
                {
                    Marshal.WriteByte(block, offset, 1);
                }
            }

            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Completed };
        }
        catch (OutOfMemoryException)
        {
            return new WorkerResult { Protocol = IpcProtocol.Version, Outcome = WorkerOutcome.Failed, Error = "out-of-memory" };
        }
        finally
        {
            foreach (var block in blocks)
            {
                Marshal.FreeHGlobal(block);
            }
        }
    }
}
