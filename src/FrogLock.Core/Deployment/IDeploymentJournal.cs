namespace FrogLock.Core.Deployment;

public interface IDeploymentJournal
{
    IReadOnlyList<JournalEntry> Scan();

    IJournalWriter Begin(OperationBegun begun);

    IReadOnlyList<JournalEvent> Read(Guid operation);

    IJournalWriter Reopen(Guid operation);
}

public interface IJournalWriter : IDisposable
{
    void Append(JournalEvent journalEvent);
}

public sealed record JournalEntry(Guid? OperationId, JournalStatus Status);

public enum JournalStatus
{
    Open,

    Closed,

    NewerVersion,
}
