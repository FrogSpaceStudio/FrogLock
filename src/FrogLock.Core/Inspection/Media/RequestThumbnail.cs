using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection.Media;

public sealed record ThumbnailOptions(Func<Failure?> Blocked);

public sealed class RequestThumbnail(IImageSource source, IMediaWorker worker, IThumbnailCache cache, IInspectionStore inspections, IWriteBatch writes,
    ThumbnailOptions options)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ThumbnailKey, Flight> _flights = [];

    public bool Accepts(Uri image) => source.Accepts(image);

    public Failure? Blocked() => options.Blocked()
        ?? (inspections.LatestIsolationCheck()?.Availability == IsolationAvailability.Available
            ? null
            : new Failure(FailureCode.ImagesNeedIsolation));

    public async Task<Thumbnail?> ExecuteAsync(Uri image, ThumbnailSpec spec, CancellationToken cancellationToken, long place = 0)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(spec);
        if (Blocked() is not null)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var key = new ThumbnailKey(image, spec, worker.Decoder);
        Flight flight;
        bool started;
        lock (_gate)
        {
            started = !_flights.TryGetValue(key, out flight!);
            if (started)
            {
                flight = new Flight();
                _flights[key] = flight;
            }

            flight.Waiters++;
        }

        if (started)
        {
            _ = RunAsync(key, flight, place);
        }

        try
        {
            return await flight.Result.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (Leave(key, flight))
            {
                throw;
            }

            return await flight.Result.Task.ConfigureAwait(false);
        }
    }

    public async Task<Thumbnail?> FindAsync(Uri image, ThumbnailSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(spec);
        return Blocked() is null ? await cache.GetAsync(new ThumbnailKey(image, spec, worker.Decoder), cancellationToken).ConfigureAwait(false) : null;
    }

    private async Task RunAsync(ThumbnailKey key, Flight flight, long place)
    {
        try
        {
            var thumbnail = await cache.GetAsync(key, flight.Cancel.Token).ConfigureAwait(false);
            if (thumbnail is null)
            {
                var encoded = await source.FetchAsync(key.Source, flight.Cancel.Token, place).ConfigureAwait(false);
                lock (_gate)
                {
                    flight.Arrived = true;
                }

                thumbnail = await IsolationGate.RunAsync(inspections, writes, () => worker.DecodeAsync(encoded, key.Spec, CancellationToken.None)).ConfigureAwait(false);
                await cache.PutAsync(key, thumbnail, CancellationToken.None).ConfigureAwait(false);
            }

            flight.Result.TrySetResult(thumbnail);
        }
        catch (OperationCanceledException) when (flight.Cancel.IsCancellationRequested)
        {
            flight.Result.TrySetCanceled(flight.Cancel.Token);
        }
        catch (Exception exception) when (exception is ThumbnailUnavailableException or WorkerFailedException or IsolationUnavailableException)
        {
            flight.Result.TrySetResult(null);
        }
        catch (Exception exception)
        {
            flight.Result.TrySetException(exception);
        }
        finally
        {
            lock (_gate)
            {
                Remove(key, flight);
            }
        }
    }

    private bool Leave(ThumbnailKey key, Flight flight)
    {
        lock (_gate)
        {
            if (--flight.Waiters > 0)
            {
                return true;
            }

            if (flight.Arrived)
            {
                return false;
            }

            Remove(key, flight);
        }

        flight.Cancel.Cancel();
        return false;
    }

    private void Remove(ThumbnailKey key, Flight flight)
    {
        if (_flights.TryGetValue(key, out var current) && current == flight)
        {
            _flights.Remove(key);
        }
    }

    private sealed class Flight
    {
        public int Waiters { get; set; }

        public bool Arrived { get; set; }

        public CancellationTokenSource Cancel { get; } = new();

        public TaskCompletionSource<Thumbnail?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
