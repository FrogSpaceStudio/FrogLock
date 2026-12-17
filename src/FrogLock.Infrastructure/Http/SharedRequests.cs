namespace FrogLock.Infrastructure.Http;

internal sealed class SharedRequests<T>
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Flight> _flights = new(StringComparer.Ordinal);

    public Task<T> GetAsync(string key, Func<CancellationToken, Task<T>> fetch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return GetAsync(key, (_, shared) => fetch(shared), cancellationToken);
    }

    public async Task<T> GetAsync(string key, Func<Func<bool>, CancellationToken, Task<T>> fetch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        cancellationToken.ThrowIfCancellationRequested();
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
            _ = RunAsync(key, flight, fetch);
        }

        try
        {
            return await flight.Result.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!Leave(key, flight))
            {
                return await flight.Result.Task.ConfigureAwait(false);
            }

            throw;
        }
    }

    private async Task RunAsync(string key, Flight flight, Func<Func<bool>, CancellationToken, Task<T>> fetch)
    {
        T value;
        try
        {
            value = await fetch(() => GoOut(flight), flight.Cancel.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (flight.Cancel.IsCancellationRequested)
        {
            Forget(key, flight);
            flight.Result.TrySetCanceled(flight.Cancel.Token);
            return;
        }
        catch (Exception exception)
        {
            Forget(key, flight);
            flight.Result.TrySetException(exception);
            return;
        }

        Forget(key, flight);
        flight.Result.TrySetResult(value);
    }

    private bool GoOut(Flight flight)
    {
        lock (_gate)
        {
            flight.Out = !flight.Abandoned;
            return flight.Out;
        }
    }

    private bool Leave(string key, Flight flight)
    {
        lock (_gate)
        {
            if (flight.Out)
            {
                return false;
            }

            if (--flight.Waiters > 0)
            {
                return true;
            }

            flight.Abandoned = true;
            Remove(key, flight);
        }

        flight.Cancel.Cancel();
        return true;
    }

    private void Forget(string key, Flight flight)
    {
        lock (_gate)
        {
            Remove(key, flight);
        }
    }

    private void Remove(string key, Flight flight)
    {
        if (_flights.TryGetValue(key, out var current) && current == flight)
        {
            _flights.Remove(key);
        }
    }

    private sealed class Flight
    {
        public int Waiters { get; set; }

        public bool Out { get; set; }

        public bool Abandoned { get; set; }

        public CancellationTokenSource Cancel { get; } = new();

        public TaskCompletionSource<T> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
