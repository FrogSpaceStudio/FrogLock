using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public interface IPackageWorker
{
    InspectorVersion Inspector { get; }

    Task<IsolationEvidence> RunSelfTestAsync(CancellationToken cancellationToken);

    Task<InspectionReport> InspectAsync(Sha256 artifact, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExtractedSet>> ExtractAsync(InspectionReport inspected, CancellationToken cancellationToken);
}
