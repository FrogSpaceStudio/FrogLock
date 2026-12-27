using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Performance;

public interface IConVarStore
{
    ConVarChoice? Find(Guid installationId, string name);

    ConVarChoice? Find(WriteTransaction batch, Guid installationId, string name);

    IReadOnlyList<ConVarChoice> All(Guid installationId);

    IReadOnlyList<ConVarChoice> All(WriteTransaction batch, Guid installationId);

    void Save(WriteTransaction batch, Guid installationId, ConVarChoice choice);
}

public sealed record ConVarChoice(string Name, string Value, bool IsOn)
{
    public string? Replaces { get; init; }
}
