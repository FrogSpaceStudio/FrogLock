using FrogLock.Core.Catalog;
using FrogLock.Core.Common;

namespace FrogLock.Core.Downloads;

public interface IDownloadStore
{
    void Save(WriteTransaction batch, DownloadJob job);

    DownloadJob? Find(Guid id);

    IReadOnlyList<DownloadJob> ForItem(ProviderItemId item);

    IReadOnlyList<DownloadJob> Active();

    IReadOnlyList<DownloadJob> Paused();
}
