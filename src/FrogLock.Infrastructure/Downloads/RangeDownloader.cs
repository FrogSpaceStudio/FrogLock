using System.Net;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Infrastructure.FileSystem;
using FrogLock.Infrastructure.Http;

namespace FrogLock.Infrastructure.Downloads;

[SupportedOSPlatform("windows")]
internal sealed class RangeDownloader : IRangeDownloader
{
    private const int ChunkBytes = 64 * 1024;

    private readonly BoundedHttpClient? _http;
    private readonly string _directory;
    private readonly Func<string, long> _availableBytes;

    public RangeDownloader(BoundedHttpClient? http, string directory)
        : this(http, directory, DiskSpace.AvailableBytes)
    {
    }

    internal RangeDownloader(BoundedHttpClient? http, string directory, Func<string, long> availableBytes)
    {
        _http = http;
        _directory = Path.GetFullPath(directory);
        _availableBytes = availableBytes;
    }

    public long PartialLength(Guid jobId) => Part(jobId).Length;

    public bool CanResume(Guid jobId) => Part(jobId).ReadValidator()?.Condition is not null;

    public long AvailableBytes()
    {
        Directory.CreateDirectory(_directory);
        return _availableBytes(_directory);
    }

    public void Discard(Guid jobId)
    {
        if (Directory.Exists(_directory))
        {
            Part(jobId).Delete();
        }
    }

    public async Task<RangeTransfer> DownloadAsync(Guid jobId, Uri url, long maxBytes, IProgress<long> received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(received);
        if (_http is null)
        {
            throw new DownloadFailedException(DownloadFailure.Permanent, new Failure(FailureCode.DownloadsNotAuthorized));
        }

        var part = Part(jobId);
        var validator = part.ReadValidator();
        var length = part.Length;
        var restarted = false;
        if (length > 0 && (validator?.Condition is null || length > validator.Total || validator.Total > maxBytes))
        {
            part.Delete();
            (length, restarted) = (0, true);
        }

        if (length > 0 && length == validator!.Total)
        {
            return new RangeTransfer(part.Path, length, restarted);
        }

        while (true)
        {
            var range = length > 0 ? new ByteRange(length, validator!.Condition!) : null;
            HttpExchange response;
            try
            {
                response = await _http.GetStreamAsync(url, range, maxBytes, cancellationToken);
            }
            catch (HttpFailureException failure) when (range is not null && failure.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                part.Delete();
                (length, restarted) = (0, true);
                continue;
            }
            catch (HttpFailureException failure)
            {
                throw Translate(failure);
            }

            using (response)
            {
                if (range is not null && response.StatusCode == HttpStatusCode.PartialContent)
                {
                    if (!Continues(response, length, validator!))
                    {
                        part.Delete();
                        (length, restarted) = (0, true);
                        continue;
                    }
                }
                else if (response.StatusCode == HttpStatusCode.OK)
                {
                    restarted |= length > 0;
                    validator = PartValidator.Of(response.Headers, response.ContentHeaders);
                    if (validator.Total > maxBytes)
                    {
                        throw TooLarge(url);
                    }

                    part.Begin(validator);
                    length = 0;
                }
                else
                {
                    throw new DownloadFailedException(DownloadFailure.Permanent,
                        new Failure(FailureCode.HostNotADownload) { Source = url.IdnHost, Number = (int)response.StatusCode });
                }

                if (!await CopyAsync(response, part, length, validator!.Total ?? maxBytes, received, url, cancellationToken))
                {
                    part.Delete();
                    if (range is null)
                    {
                        throw TooLarge(url);
                    }

                    (length, restarted) = (0, true);
                    continue;
                }
            }

            var final = part.Length;
            if (validator!.Total is { } total && final != total)
            {
                throw new DownloadFailedException(DownloadFailure.Transient, new Failure(FailureCode.HostConnectionCut) { Source = url.IdnHost });
            }

            return new RangeTransfer(part.Path, final, restarted);
        }
    }

    private static bool Continues(HttpExchange response, long length, PartValidator validator) =>
        response.ContentHeaders.ContentRange is { Unit: "bytes", From: { } from, To: { } to, Length: { } total }
        && from == length && to == total - 1 && total == validator.Total
        && (validator.ETag is not null
            ? response.Headers.ETag is { IsWeak: false } etag && etag.ToString() == validator.ETag
            : validator.LastModified is { } date && response.ContentHeaders.LastModified == date);

    private static async Task<bool> CopyAsync(HttpExchange response, PartFile part, long start, long limit, IProgress<long> received, Uri url,
        CancellationToken cancellationToken)
    {
        var output = part.OpenAppend();
        await using (output.ConfigureAwait(false))
        {
            var buffer = new byte[ChunkBytes];
            var length = start;
            while (true)
            {
                int read;
                try
                {
                    read = await response.ReadAsync(buffer);
                }
                catch (HttpFailureException failure)
                {
                    throw failure.Failure == HttpFailure.TooLarge ? TooLarge(url) : Translate(failure);
                }

                if (read == 0)
                {
                    return true;
                }

                if (length + read > limit)
                {
                    return false;
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                length += read;
                received.Report(length);
            }
        }
    }

    private PartFile Part(Guid jobId) => new(_directory, jobId);

    private static DownloadFailedException TooLarge(Uri url) =>
        new(DownloadFailure.Permanent, new Failure(FailureCode.HostTooMuch) { Source = url.IdnHost });

    private static DownloadFailedException Translate(HttpFailureException failure)
    {
        var host = failure.Host;
        var code = (int?)failure.StatusCode;
        return failure.Failure switch
        {
            HttpFailure.Deferred => new(DownloadFailure.Limited, new Failure(FailureCode.HostWait) { Source = host }, failure.RetryAt, failure),
            _ when RetryPolicy.IsTransient(failure) => new(DownloadFailure.Transient, failure.Failure switch
            {
                HttpFailure.Status => new Failure(FailureCode.HostNotResponding) { Source = host, Number = code },
                HttpFailure.Timeout => new Failure(FailureCode.HostTimeout) { Source = host },
                _ => new Failure(FailureCode.HostUnreachable) { Source = host },
            }, innerException: failure),
            HttpFailure.Status when failure.StatusCode == HttpStatusCode.Forbidden => new(DownloadFailure.Permanent,
                new Failure(FailureCode.HostForbidden) { Source = host }, innerException: failure),
            HttpFailure.Status when failure.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone => new(DownloadFailure.Permanent,
                new Failure(FailureCode.HostGone) { Source = host, Number = code }, innerException: failure),
            HttpFailure.Status => new(DownloadFailure.Permanent, new Failure(FailureCode.HostError) { Source = host, Number = code }, innerException: failure),
            HttpFailure.Refused => new(DownloadFailure.Permanent, new Failure(FailureCode.HostRefused) { Source = host }, innerException: failure),
            HttpFailure.Tls => new(DownloadFailure.Permanent, new Failure(FailureCode.HostTls) { Source = host }, innerException: failure),
            HttpFailure.TooLarge => new(DownloadFailure.Permanent, new Failure(FailureCode.HostTooMuch) { Source = host }, innerException: failure),
            _ => new(DownloadFailure.Permanent, new Failure(FailureCode.HostUnreachable) { Source = host }, innerException: failure),
        };
    }
}
