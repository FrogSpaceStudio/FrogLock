using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Common;
using FrogLock.Core.Preview;
using FrogLock.Infrastructure.Http;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal sealed partial class GameBananaSounds(BoundedHttpClient http, ILogger<GameBananaSounds> logger) : ISoundSource
{
    private const int ChunkBytes = 64 * 1024;

    public static IReadOnlyList<string> Hosts { get; } = ["files.gamebanana.com"];

    public static bool Accepts(Uri sound) =>
        sound.IsAbsoluteUri && sound.Scheme == Uri.UriSchemeHttps && sound.IsDefaultPort && Hosts.Contains(sound.IdnHost, StringComparer.Ordinal);

    public async Task<byte[]> FetchAsync(Uri sound, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sound);
        if (!Accepts(sound))
        {
            throw new FailureException(new Failure(FailureCode.SoundNotDownloaded));
        }

        try
        {
            using var exchange = await http.GetStreamAsync(sound, range: null, SoundLimits.Default.MaxEncodedBytes, cancellationToken).ConfigureAwait(false);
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
            throw new FailureException(new Failure(FailureCode.SoundNotDownloaded), exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "La muestra de un sonido de GameBanana no llegó: {Failure}")]
    private static partial void FetchFailedLog(ILogger logger, Exception exception, HttpFailure failure);
}
