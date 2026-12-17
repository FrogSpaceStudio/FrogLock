using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public interface IVpkIndexStore
{
    IReadOnlySet<Sha256> Indexed(InspectorVersion inspector);

    IReadOnlyDictionary<Sha256, VpkEntryIndex> Find(IReadOnlyCollection<Sha256> directories, InspectorVersion inspector);

    Task SaveAsync(VpkEntryIndex index, CancellationToken cancellationToken);
}
