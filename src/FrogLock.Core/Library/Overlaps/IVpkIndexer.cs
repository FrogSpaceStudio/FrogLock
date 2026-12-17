using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public interface IVpkIndexer
{
    InspectorVersion Inspector { get; }

    Task<VpkEntryIndex> IndexAsync(VpkSet vpkSet, CancellationToken cancellationToken);
}
