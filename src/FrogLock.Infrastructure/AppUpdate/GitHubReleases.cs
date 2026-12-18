using System.Net;
using System.Security.Cryptography;
using FrogLock.Core.AppUpdate;
using FrogLock.Infrastructure.Http;

namespace FrogLock.Infrastructure.AppUpdate;

internal sealed class GitHubReleases(BoundedHttpClient http, string downloadFolder) : IAppUpdateFeed, IAppUpdateDownloader
{
    public static readonly IReadOnlyList<string> Hosts = ["github.com", "release-assets.githubusercontent.com"];

    public static readonly Uri Feed = new("https://github.com/FrogSpaceStudio/FrogLock/releases/latest/download/froglock-update.json");

    public static string DefaultFolder => Path.Combine(Path.GetTempPath(), "FrogLock-update");

    public async Task<byte[]> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await http.GetBytesAsync(Feed, cancellationToken);
        }
        catch (HttpFailureException failure)
        {
            throw Unavailable(failure);
        }
    }

    public async Task<DownloadedSetup> DownloadAsync(SetupFile setup, IProgress<long>? received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(setup);
        Directory.CreateDirectory(downloadFolder);
        foreach (var stale in Directory.EnumerateFiles(downloadFolder))
        {
            TryDelete(stale);
        }

        var path = Path.Combine(downloadFolder, setup.Name);
        try
        {
            using var exchange = await http.GetStreamAsync(setup.Url, range: null, maxBodyBytes: setup.Size, cancellationToken);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await exchange.ReadAsync(buffer)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    total += read;
                    received?.Report(total);
                }
            }

            return new DownloadedSetup(path, total, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        catch (HttpFailureException failure)
        {
            TryDelete(path);
            throw Unavailable(failure);
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    public void Discard(DownloadedSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        TryDelete(setup.Path);
    }

    private static AppUpdateUnavailableException Unavailable(HttpFailureException failure)
    {
        var reason = failure switch
        {
            { Failure: HttpFailure.Status, StatusCode: HttpStatusCode.NotFound } => FeedUnavailableReason.NotPublished,
            { Failure: HttpFailure.Refused or HttpFailure.TooLarge or HttpFailure.Tls } => FeedUnavailableReason.Refused,
            _ => FeedUnavailableReason.Unreachable,
        };
        return new AppUpdateUnavailableException(reason, failure.Message, failure);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
