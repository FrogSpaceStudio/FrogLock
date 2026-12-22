namespace FrogLock.Infrastructure.Http;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "El semáforo no crea su WaitHandle: no retiene recursos, y el presupuesto vive lo que la app.")]
internal sealed class RequestBudget
{
    private readonly int _burst;
    private readonly TimeSpan _interval;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    private readonly SemaphoreSlim _mediaTurn = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _deferred = new(StringComparer.Ordinal);
    private double _tokens;
    private long _refilledAt;
    private TaskCompletionSource _refunded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public RequestBudget(int burst, TimeSpan interval, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(burst, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        _burst = burst;
        _interval = interval;
        _time = time;
        _tokens = burst;
        _refilledAt = time.GetTimestamp();
    }

    public static RequestBudget Conservative(TimeProvider time) => new(4, TimeSpan.FromSeconds(1), time);

    public static RequestBudget Images(TimeProvider time) => new(16, TimeSpan.FromMilliseconds(125), time);

    public async ValueTask ReserveAsync(string host, RequestPriority priority, TimeSpan maxDeferral, CancellationToken cancellationToken)
    {
        if (priority != RequestPriority.Media)
        {
            await WaitForTurnAsync(host, priority, maxDeferral, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _mediaTurn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WaitForTurnAsync(host, priority, maxDeferral, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _mediaTurn.Release();
        }
    }

    private async ValueTask WaitForTurnAsync(string host, RequestPriority priority, TimeSpan maxDeferral, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var turn = Take(host, priority, maxDeferral);
            if (turn.Wait == TimeSpan.Zero)
            {
                return;
            }

            if (turn.Holding)
            {
                try
                {
                    await Task.Delay(turn.Wait, _time, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Refund();
                    throw;
                }

                if (!IsDeferred(host))
                {
                    return;
                }

                Refund();
                continue;
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            await Task.WhenAny(Task.Delay(turn.Wait, _time, stop.Token), turn.Refunded).ConfigureAwait(false);
            stop.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public void Defer(string host, DateTimeOffset until)
    {
        lock (_gate)
        {
            if (!_deferred.TryGetValue(host, out var current) || until > current)
            {
                _deferred[host] = until;
            }
        }
    }

    private Turn Take(string host, RequestPriority priority, TimeSpan maxDeferral)
    {
        lock (_gate)
        {
            Refill();
            var refunded = _refunded.Task;
            if (_deferred.TryGetValue(host, out var until) && until - _time.GetUtcNow() is var deferral && deferral > TimeSpan.Zero)
            {
                return deferral > maxDeferral
                    ? throw new HttpFailureException(HttpFailure.Deferred, host, $"{host} pidió esperar y su espera no ha terminado.", retryAt: until)
                    : new Turn(deferral, Holding: false, refunded);
            }

            if (priority == RequestPriority.Interactive)
            {
                _tokens--;
                return new Turn(_tokens >= 0 ? TimeSpan.Zero : -_tokens * _interval, Holding: true, refunded);
            }

            var reserve = Math.Min(priority == RequestPriority.Media ? 1 : 2, _burst - 1);
            if (_tokens - 1 >= reserve)
            {
                _tokens--;
                return new Turn(TimeSpan.Zero, Holding: false, refunded);
            }

            var wait = (reserve + 1 - _tokens) * _interval;
            return new Turn(wait > TimeSpan.Zero ? wait : TimeSpan.FromTicks(1), Holding: false, refunded);
        }
    }

    private bool IsDeferred(string host)
    {
        lock (_gate)
        {
            return _deferred.TryGetValue(host, out var until) && until > _time.GetUtcNow();
        }
    }

    private void Refund()
    {
        TaskCompletionSource refunded;
        lock (_gate)
        {
            Refill();
            _tokens = Math.Min(_burst, _tokens + 1);
            refunded = _refunded;
            _refunded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        refunded.SetResult();
    }

    private void Refill()
    {
        var now = _time.GetTimestamp();
        _tokens = Math.Min(_burst, _tokens + (_time.GetElapsedTime(_refilledAt, now) / _interval));
        _refilledAt = now;
    }

    private readonly record struct Turn(TimeSpan Wait, bool Holding, Task Refunded);
}
