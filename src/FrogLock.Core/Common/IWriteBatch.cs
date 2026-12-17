namespace FrogLock.Core.Common;

public interface IWriteBatch
{
    Task ExecuteAsync(Action<WriteTransaction> writes, CancellationToken cancellationToken);

    Task<T> ExecuteAsync<T>(Func<WriteTransaction, T> writes, CancellationToken cancellationToken);
}

public abstract class WriteTransaction
{
}
