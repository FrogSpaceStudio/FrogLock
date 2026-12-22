namespace FrogLock.Core.Inspection.Media;

public interface IMediaWorker
{
    string Decoder { get; }

    Task<Thumbnail> DecodeAsync(ReadOnlyMemory<byte> encoded, ThumbnailSpec spec, CancellationToken cancellationToken);
}

public interface IImageSource
{
    Task<byte[]> FetchAsync(Uri image, CancellationToken cancellationToken, long place = 0);

    bool Accepts(Uri image);
}

public interface IThumbnailCache
{
    Task<Thumbnail?> GetAsync(ThumbnailKey key, CancellationToken cancellationToken);

    Task PutAsync(ThumbnailKey key, Thumbnail thumbnail, CancellationToken cancellationToken);
}

public sealed class ThumbnailUnavailableException(string reason, Exception? inner = null) : InvalidOperationException(reason, inner);
