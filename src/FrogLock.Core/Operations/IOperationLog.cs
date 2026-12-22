using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public interface IOperationLog
{
    void Save(WriteTransaction batch, Operation operation);

    IReadOnlyList<Operation> Unfinished();

    IReadOnlyList<Operation> Recent(int count);

    IReadOnlyList<Operation> Unresolved();

    void RemoveFromList(WriteTransaction batch, Guid id, DateTimeOffset at);

    Operation? Find(Guid id);
}
