namespace FrogLock.Infrastructure.Http;

internal sealed class OrderedGate(int capacity, TimeSpan gather) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly PriorityQueue<TaskCompletionSource, (long Place, long Arrival)> _waiting = new();
    private readonly CancellationTokenSource _closed = new();
    private int _free = capacity;
    private long _arrivals;
    private bool _gathering;

    public async Task EnterAsync(long place, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _waiting.Enqueue(turn, (place, _arrivals++));
            if (!_gathering && _free > 0)
            {
                _gathering = true;
                _ = AdmitAfterGatheringAsync();
            }
        }

        await using var leaving = cancellationToken.Register(() => turn.TrySetCanceled(cancellationToken));
        await turn.Task.ConfigureAwait(false);
    }

    public void Exit()
    {
        lock (_lock)
        {
            _free++;
            if (!_gathering)
            {
                Admit();
            }
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
    }

    private async Task AdmitAfterGatheringAsync()
    {
        try
        {
            await Task.Delay(gather, _closed.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_lock)
        {
            _gathering = false;
            Admit();
        }
    }

    private void Admit()
    {
        while (_free > 0 && _waiting.TryDequeue(out var next, out _))
        {
            if (next.TrySetResult())
            {
                _free--;
            }
        }
    }
}
