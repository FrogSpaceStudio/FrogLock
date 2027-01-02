using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Inspection.Media;
using FrogLock.Infrastructure.Http;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Catalog;

internal sealed partial class YouTubeCovers(BoundedHttpClient http, ILogger<YouTubeCovers> logger) : IImageSource
{
    private const int ChunkBytes = 64 * 1024;

    public static IReadOnlyList<string> Hosts { get; } = ["i.ytimg.com"];

    public bool Accepts(Uri image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return image.IsAbsoluteUri && image.Scheme == Uri.UriSchemeHttps && image.IsDefaultPort && Hosts.Contains(image.IdnHost, StringComparer.Ordinal);
    }

    public async Task<byte[]> FetchAsync(Uri image, CancellationToken cancellationToken, long place = 0)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!Accepts(image))
        {
            throw new ThumbnailUnavailableException("La portada no está en el host de portadas de YouTube.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var exchange = await http.GetStreamAsync(image, range: null, MediaLimits.Default.MaxEncodedBytes, CancellationToken.None,
                RequestPriority.Media).ConfigureAwait(false);
            var body = new MemoryStream();
            var chunk = new byte[ChunkBytes];
            int read;
            while ((read = await exchange.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                body.Write(chunk, 0, read);
            }

            return body.ToArray();
        }
        catch (HttpFailureException exception)
        {
            FetchFailedLog(logger, exception, exception.Failure);
            throw new ThumbnailUnavailableException("No se pudo obtener la portada de YouTube.", exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "La portada de un vídeo de YouTube no llegó: {Failure}")]
    private static partial void FetchFailedLog(ILogger logger, Exception exception, HttpFailure failure);
}
