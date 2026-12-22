using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Downloads;

public sealed class RunDownload(
    IDownloadStore downloads,
    IRangeDownloader transfers,
    ICatalogProvider catalog,
    VerifyDownload verify,
    CancelDownload cancel,
    IWriteBatch writes,
    DownloadOptions options,
    TimeProvider time)
{
    public static long SpaceNeeded(long size, long partial = 0) => size - Math.Min(partial, size) + size;

    public async Task<DownloadJob> ExecuteAsync(Guid jobId, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var job = downloads.Find(jobId) ?? throw new FailureException(new Failure(FailureCode.DownloadNotFound) { Detail = jobId.ToString() });
        if (job.State == DownloadState.Completed)
        {
            return job;
        }

        if (job.State == DownloadState.Cancelled)
        {
            throw new FailureException(new Failure(FailureCode.DownloadCancelled) { Subject = job.Source.ItemName });
        }

        try
        {
            return await RunAsync(job, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await cancel.StoppedAsync(jobId).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<DownloadJob> RunAsync(DownloadJob job, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var failures = 0;
        var waiting = OperationPhase.Waiting;
        while (true)
        {
            if (options.Blocked() is { } blocked)
            {
                throw await FailAsync(job, new Failure(FailureCode.DownloadNotAllowed) { Subject = job.Source.ItemName, Cause = blocked }, null)
                    .ConfigureAwait(false);
            }

            if (job.RetryAt is { } until && until > time.GetUtcNow())
            {
                progress.Report(OperationProgress.In(waiting) with { Until = until });
                await Task.Delay(until - time.GetUtcNow() is { Ticks: > 0 } wait ? wait : TimeSpan.Zero, time, cancellationToken).ConfigureAwait(false);
            }

            job = await SaveAsync(job with { State = DownloadState.Running, RetryAt = null }, cancellationToken).ConfigureAwait(false);
            try
            {
                progress.Report(OperationProgress.In(OperationPhase.Resolving));
                ResolvedDownload resolved;
                try
                {
                    resolved = await ResolveAsync(job.Source, cancellationToken).ConfigureAwait(false);
                }
                catch (DownloadFailedException gone) when (IsNoLongerOffered(gone.Failure) && job.Source.PickedByFrogLock)
                {
                    if (await PickAgainAsync(job, cancellationToken).ConfigureAwait(false) is not { } picked)
                    {
                        throw;
                    }

                    job = picked;
                    resolved = await ResolveAsync(job.Source, cancellationToken).ConfigureAwait(false);
                }

                return await AttemptAsync(job, resolved, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (DownloadFailedException failure) when (failure.Kind != DownloadFailure.Permanent)
            {
                failures++;
                var now = time.GetUtcNow();
                var retryAt = failure.RetryAt is { } asked && asked > now ? asked : now + options.Backoff(failures, Random.Shared.NextDouble());
                var limited = failure.Kind == DownloadFailure.Limited;
                if (limited && retryAt - now > options.MaxProviderWait)
                {
                    throw await FailAsync(job, new Failure(FailureCode.DownloadProviderWait)
                    {
                        Subject = job.Source.ItemName,
                        Source = job.Source.Item.Provider.ToString(),
                        At = retryAt,
                        Kept = Kept(job),
                    }, failure).ConfigureAwait(false);
                }

                if (failures >= options.MaxAttempts)
                {
                    throw await FailAsync(job, new Failure(FailureCode.DownloadGaveUp)
                    {
                        Subject = job.Source.ItemName,
                        Number = failures,
                        Cause = failure.Failure,
                        Kept = Kept(job),
                    }, failure).ConfigureAwait(false);
                }

                waiting = limited ? OperationPhase.ProviderLimited : OperationPhase.Waiting;
                job = await SaveAsync(job with { State = DownloadState.Waiting, RetryAt = retryAt, Failure = failure.Failure }, cancellationToken).ConfigureAwait(false);
            }
            catch (DownloadFailedException failure)
            {
                throw await FailAsync(job, new Failure(FailureCode.DownloadFailed) { Subject = job.Source.ItemName, Cause = failure.Failure, Kept = Kept(job) }, failure)
                    .ConfigureAwait(false);
            }
            catch (NotEnoughSpaceException space)
            {
                throw await FailAsync(job, new Failure(FailureCode.DownloadNoSpace) { Subject = job.Source.ItemName, Number = space.MissingBytes, Kept = Kept(job) }, space)
                    .ConfigureAwait(false);
            }
            catch (ContentMismatchException mismatch)
            {
                throw await FailAsync(job, new Failure(FailureCode.DownloadMismatch)
                {
                    Subject = job.Source.ItemName,
                    Source = job.Source.Item.Provider.ToString(),
                    Cause = mismatch.Failure,
                }, mismatch).ConfigureAwait(false);
            }
        }
    }

    public static bool IsNoLongerOffered(Failure? failure) =>
        failure is { Code: FailureCode.DownloadChanged } or { Code: FailureCode.CatalogUnavailable, Number: (long)CatalogFailureKind.FileWithdrawn }
        || (failure?.Cause is { } cause && IsNoLongerOffered(cause));

    private async Task<ResolvedDownload> ResolveAsync(DownloadSource source, CancellationToken cancellationToken)
    {
        if (source.Size > options.MaxBytes)
        {
            throw new DownloadFailedException(DownloadFailure.Permanent, new Failure(FailureCode.DownloadTooLarge) { Number = source.Size, Limit = options.MaxBytes });
        }

        ResolvedDownload resolved;
        try
        {
            resolved = await catalog.ResolveDownloadAsync(source.Item, source.File, cancellationToken).ConfigureAwait(false);
        }
        catch (CatalogUnavailableException unavailable)
        {
            throw FromCatalog(unavailable);
        }

        return resolved.Size == source.Size && resolved.Md5Hint == source.Md5Hint ? resolved
            : throw new DownloadFailedException(DownloadFailure.Permanent, new Failure(FailureCode.DownloadChanged) { Source = source.Item.Provider.ToString() });
    }

    private async Task<DownloadJob?> PickAgainAsync(DownloadJob job, CancellationToken cancellationToken)
    {
        var source = job.Source;
        IReadOnlyDictionary<long, ModRelease> offered;
        try
        {
            offered = await catalog.GetReleasesAsync(source.Item.Section, [source.Item.Id], cancellationToken).ConfigureAwait(false);
        }
        catch (CatalogUnavailableException unavailable)
        {
            throw FromCatalog(unavailable);
        }

        if (!offered.TryGetValue(source.Item.Id, out var release) || CollectionPlan.OptionsOf(release) is not [var file, ..]
            || (file.Id == source.File && file.Size == source.Size && file.Md5Hint == source.Md5Hint))
        {
            return null;
        }

        var started = Kept(job);
        transfers.Discard(job.Id);
        return await SaveAsync(job with
        {
            Source = DownloadSource.Of(release, source.ItemName, file) with { PickedByFrogLock = true },
            Restarted = job.Restarted || started,
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DownloadJob> AttemptAsync(DownloadJob job, ResolvedDownload resolved, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var source = job.Source;
        var partial = transfers.PartialLength(job.Id);
        var needed = SpaceNeeded(source.Size, partial);
        var available = transfers.AvailableBytes();
        if (needed > available)
        {
            throw new NotEnoughSpaceException(needed - available, "downloads");
        }

        progress.Report(new OperationProgress(partial, source.Size) { Phase = OperationPhase.Downloading });
        var transfer = await transfers.DownloadAsync(job.Id, resolved.Url, options.CapFor(source.Size),
            new Relay(received => progress.Report(new OperationProgress(received, source.Size) { Phase = OperationPhase.Downloading })),
            cancellationToken).ConfigureAwait(false);
        progress.Report(OperationProgress.In(OperationPhase.Verifying));
        return await verify.ExecuteAsync(job, transfer, cancellationToken).ConfigureAwait(false);
    }

    private static DownloadFailedException FromCatalog(CatalogUnavailableException unavailable) => unavailable.Failure.Kind switch
    {
        CatalogFailureKind.Offline => new(DownloadFailure.Transient, unavailable.Failure.AsFailure(), innerException: unavailable),
        CatalogFailureKind.Limited => new(DownloadFailure.Limited, unavailable.Failure.AsFailure(), unavailable.Failure.RetryAt, unavailable),
        _ => new(DownloadFailure.Permanent, unavailable.Failure.AsFailure(), innerException: unavailable),
    };

    private async Task<DownloadFailedException> FailAsync(DownloadJob job, Failure failure, Exception? cause)
    {
        await SaveAsync(job with { State = DownloadState.Failed, RetryAt = null, Failure = failure }, CancellationToken.None).ConfigureAwait(false);
        return new DownloadFailedException(DownloadFailure.Permanent, failure, innerException: cause);
    }

    private async Task<DownloadJob> SaveAsync(DownloadJob job, CancellationToken cancellationToken)
    {
        await writes.ExecuteAsync(batch => downloads.Save(batch, job), cancellationToken).ConfigureAwait(false);
        return job;
    }

    private bool Kept(DownloadJob job) => transfers.PartialLength(job.Id) > 0;

    private sealed class Relay(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
