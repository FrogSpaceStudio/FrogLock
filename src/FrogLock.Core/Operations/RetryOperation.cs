using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public sealed class RetryOperation(IOperationLog log, OperationQueue queue)
{
    public Task<Operation> ExecuteAsync(Guid operationId, CancellationToken cancellationToken)
    {
        var operation = log.Find(operationId) ?? throw new FailureException(new Failure(FailureCode.OperationNotFound) { Detail = operationId.ToString() });
        return operation.State is OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted
            ? queue.EnqueueAsync(operation.Kind, operation.InstallationId, operation.Input, cancellationToken)
            : throw new FailureException(new Failure(FailureCode.OperationNotRetryable) { Detail = $"{operationId} {operation.State}" });
    }
}
