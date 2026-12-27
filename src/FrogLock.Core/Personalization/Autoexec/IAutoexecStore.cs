using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Autoexec;

public interface IAutoexecStore
{
    IReadOnlyList<AutoexecChoice> Choices(Guid installationId);

    IReadOnlyList<AutoexecChoice> Choices(WriteTransaction batch, Guid installationId);

    void Save(WriteTransaction batch, Guid installationId, IReadOnlyList<AutoexecChoice> choices);

    bool HasBlock(Guid installationId);

    void SaveHasBlock(WriteTransaction batch, Guid installationId, bool hasBlock);
}
