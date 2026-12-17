namespace FrogLock.Core.Launch;

public sealed record PendingRemount(string PlanHash, LaunchMode Reason, Guid RetiredBy, DateTimeOffset RetiredAt);

public interface IPendingRemountStore
{
    PendingRemount? Read();

    void Save(PendingRemount pending);

    void Clear();
}
