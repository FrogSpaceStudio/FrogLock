using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public interface IInspectionStore
{
    void SaveReport(WriteTransaction batch, InspectionReport report);

    InspectionReport? FindReport(Sha256 artifact, InspectorVersion inspector);

    void SaveDecision(WriteTransaction batch, TrustDecision decision);

    IReadOnlyList<TrustDecision> DecisionsFor(Sha256 artifact);

    IReadOnlyDictionary<Sha256, IReadOnlyList<TrustDecision>> DecisionsFor(IReadOnlyCollection<Sha256> artifacts);

    void SaveIsolationCheck(WriteTransaction batch, IsolationStatus status);

    IsolationStatus? LatestIsolationCheck();
}
