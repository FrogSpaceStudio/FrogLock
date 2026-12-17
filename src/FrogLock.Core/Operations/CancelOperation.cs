namespace FrogLock.Core.Operations;

public sealed class CancelOperation(OperationQueue queue)
{
    public Task ExecuteAsync(Guid operationId, CancellationToken cancellationToken) =>
        queue.CancelAsync(operationId, cancellationToken);
}
