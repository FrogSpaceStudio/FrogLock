using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library;

public sealed class CheckApproval(IInspectionStore inspections, InspectorVersion current)
{
    public IReadOnlySet<Sha256> Execute(IEnumerable<Sha256> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        return inspections.DecisionsFor([.. packages.Distinct()])
            .Where(package => TrustDecision.StateOf(package.Value, current) == TrustState.Approved)
            .Select(package => package.Key)
            .ToHashSet();
    }
}
