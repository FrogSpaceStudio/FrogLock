using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public sealed class RemoveFailure(IOperationLog log, IWriteBatch writes, TimeProvider time)
{
    public static bool Allows(Operation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return !operation.Kind.WritesGame && operation.State is OperationState.Failed or OperationState.Interrupted;
    }

    public async Task ExecuteAsync(Guid operationId, CancellationToken cancellationToken)
    {
        if (log.Find(operationId) is { } operation && Allows(operation))
        {
            var now = time.GetUtcNow();
            await writes.ExecuteAsync(batch => log.RemoveFromList(batch, operationId, now), cancellationToken).ConfigureAwait(false);
        }
    }
}
