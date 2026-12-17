using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public interface IOperationLog
{
    void Save(WriteTransaction batch, Operation operation);

    IReadOnlyList<Operation> Unfinished();

    IReadOnlyList<Operation> Recent(int count);

    Operation? Find(Guid id);
}
