namespace FrogLock.Core.Operations;

public sealed class OperationDeclinedException : OperationCanceledException
{
    public OperationDeclinedException()
    {
    }

    public OperationDeclinedException(string message)
        : base(message)
    {
    }

    public OperationDeclinedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
