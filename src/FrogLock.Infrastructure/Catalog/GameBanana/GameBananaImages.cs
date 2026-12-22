using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Inspection.Media;
using FrogLock.Infrastructure.Http;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal sealed partial class GameBananaImages(BoundedHttpClient http, ILogger<GameBananaImages> logger) : IImageSource, IDisposable
{
    public const int MaxInFlight = 12;

    private const int ChunkBytes = 64 * 1024;

    public static IReadOnlyList<string> Hosts { get; } =
    [
        .. GameBananaMapping.ImageHosts, "files.gamebanana.com", "i.imgur.com", "i.ibb.co", "i.postimg.cc", "puu.sh",
        "cdn.discordapp.com", "media.discordapp.net",
    ];

    public bool Accepts(Uri image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return image.IsAbsoluteUri && image.Scheme == Uri.UriSchemeHttps && image.IsDefaultPort && Hosts.Contains(image.IdnHost, StringComparer.Ordinal);
    }

    private readonly SharedRequests<byte[]> _shared = new();
    private readonly OrderedGate _queue = new(MaxInFlight, TimeSpan.FromMilliseconds(20));

    public async Task<byte[]> FetchAsync(Uri image, CancellationToken cancellationToken, long place = 0)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!Accepts(image))
        {
            throw new ThumbnailUnavailableException("La imagen no está en un host de imágenes permitido.");
        }

        try
        {
            return await _shared.GetAsync(image.AbsoluteUri, async (goOut, shared) =>
            {
                await _queue.EnterAsync(place, shared).ConfigureAwait(false);
                try
                {
                    return goOut()
                        ? await ReadAsync(image, CancellationToken.None).ConfigureAwait(false)
                        : throw new OperationCanceledException(shared);
                }
                finally
                {
                    _queue.Exit();
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpFailureException exception)
        {
            FetchFailedLog(logger, exception, exception.Failure);
            throw new ThumbnailUnavailableException("No se pudo obtener la imagen de GameBanana.", exception);
        }
    }

    public void Dispose() => _queue.Dispose();

    private async Task<byte[]> ReadAsync(Uri image, CancellationToken cancellationToken)
    {
        using var exchange = await http.GetStreamAsync(image, range: null, MediaLimits.Default.MaxEncodedBytes, cancellationToken,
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Una imagen de GameBanana no llegó: {Failure}")]
    private static partial void FetchFailedLog(ILogger logger, Exception exception, HttpFailure failure);
}
