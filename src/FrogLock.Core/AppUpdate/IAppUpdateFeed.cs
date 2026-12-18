namespace FrogLock.Core.AppUpdate;

public enum FeedUnavailableReason
{
    Unreachable,

    NotPublished,

    Refused,
}

public sealed class AppUpdateUnavailableException(FeedUnavailableReason reason, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public FeedUnavailableReason Reason { get; } = reason;
}

public interface IAppUpdateFeed
{
    Task<byte[]> ReadAsync(CancellationToken cancellationToken);
}

public sealed record DownloadedSetup(string Path, long Size, string Sha256);

public interface IAppUpdateDownloader
{
    Task<DownloadedSetup> DownloadAsync(SetupFile setup, IProgress<long>? received, CancellationToken cancellationToken);

    void Discard(DownloadedSetup setup);
}

public interface IAppInstaller
{
    void Launch(DownloadedSetup setup);
}
