namespace FrogLock.Core.Downloads;

public interface IRangeDownloader
{
    long PartialLength(Guid jobId);

    bool CanResume(Guid jobId);

    long AvailableBytes();

    Task<RangeTransfer> DownloadAsync(Guid jobId, Uri url, long maxBytes, IProgress<long> received, CancellationToken cancellationToken);

    void Discard(Guid jobId);
}

public sealed record RangeTransfer(string PartialPath, long Length, bool Restarted);
