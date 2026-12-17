using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

internal static class IsolationGate
{
    public static async Task<T> RunAsync<T>(IInspectionStore inspections, IWriteBatch writes, Func<Task<T>> job)
    {
        IsolationUnavailableException.ThrowUnlessAvailable(inspections.LatestIsolationCheck());
        try
        {
            return await job().ConfigureAwait(false);
        }
        catch (IsolationUnavailableException lost) when (lost.Status is not null)
        {
            await writes.ExecuteAsync(batch => inspections.SaveIsolationCheck(batch, lost.Status), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }
}
