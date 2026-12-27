using System.Diagnostics.CodeAnalysis;
using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public delegate Task OperationWork(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken);

[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Nombre de ARQ §5 y del plan: es la cola de operaciones, no una colección.")]
public sealed class OperationQueue(
    IOperationLog log,
    IWriteBatch writes,
    IReadOnlyDictionary<OperationKind, OperationWork> work,
    TimeProvider time)
{
    internal static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Lane> _lanes = [];
    private bool _started;

    public event Action<Operation>? Changed;

    public event Action<Guid, OperationProgress>? ProgressChanged;

    internal bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _lanes.Values.Any(lane => lane.Running.Count > 0);
            }
        }
    }

    internal void Publish(Guid operation, OperationProgress progress) => ProgressChanged?.Invoke(operation, progress);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_started)
            {
                throw new InvalidOperationException("La cola de operaciones ya está en marcha.");
            }
        }

        var unfinished = log.Unfinished();
        var now = time.GetUtcNow();
        var interrupted = unfinished
            .Where(operation => operation.State == OperationState.Running)
            .Select(operation => operation with { State = OperationState.Interrupted, FinishedAt = now })
            .ToList();
        var requeued = interrupted
            .Where(operation => operation.Kind.IsIdempotent)
            .Select(operation => New(operation.Kind, operation.InstallationId, operation.Input))
            .ToList();
        await SaveAsync([.. interrupted, .. requeued], cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            _started = true;
            foreach (var operation in unfinished.Where(operation => operation.State == OperationState.Queued).Concat(requeued))
            {
                var lane = LaneOf(operation);
                lane.Waiting.Add(operation);
                lane.AwaitsIsolation |= operation.Kind.OpensThirdPartyBytes;
            }

            Pump();
        }
    }

    public void IsolationChecked()
    {
        lock (_gate)
        {
            foreach (var lane in _lanes.Values)
            {
                lane.AwaitsIsolation = false;
            }

            Pump();
        }
    }

    public Task<Operation> EnqueueAsync(OperationKind kind, string? installationId, string input, CancellationToken cancellationToken) =>
        EnqueueAsync(kind, installationId, input, null, cancellationToken);

    public async Task<Operation> EnqueueAsync(OperationKind kind, string? installationId, string input, Action<WriteTransaction>? alongside,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(input);
        if (kind.IsPerInstallation != (installationId is not null))
        {
            throw new ArgumentException($"Una operación «{kind}» {(kind.IsPerInstallation ? "necesita" : "no lleva")} instalación.", nameof(installationId));
        }

        lock (_gate)
        {
            if (!_started)
            {
                throw new InvalidOperationException("La cola de operaciones no ha arrancado: el arranque la pone en marcha tras abrir la base.");
            }
        }

        var operation = New(kind, installationId, input);
        await SaveAsync([operation], cancellationToken, alongside).ConfigureAwait(false);
        lock (_gate)
        {
            LaneOf(operation).Waiting.Add(operation);
            Pump();
        }

        return operation;
    }

    internal async Task<bool> CancelAsync(Guid operationId, CancellationToken cancellationToken)
    {
        Operation? removed = null;
        CancellationTokenSource? running = null;
        lock (_gate)
        {
            foreach (var lane in _lanes.Values)
            {
                if (lane.Running.Find(current => current.Operation.Id == operationId) is { } current)
                {
                    running = current.Cancellation;
                    break;
                }

                var index = lane.Waiting.FindIndex(operation => operation.Id == operationId);
                if (index >= 0)
                {
                    removed = lane.Waiting[index];
                    lane.Waiting.RemoveAt(index);
                    break;
                }
            }
        }

        if (running is not null)
        {
            await running.CancelAsync().ConfigureAwait(false);
            return true;
        }

        if (removed is not null)
        {
            await SaveAsync([removed with { State = OperationState.Cancelled, FinishedAt = time.GetUtcNow() }], cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private Operation New(OperationKind kind, string? installationId, string input)
    {
        var now = time.GetUtcNow();
        return new Operation(Guid.CreateVersion7(now), kind, installationId, input, OperationState.Queued, now);
    }

    private Lane LaneOf(Operation operation)
    {
        var key = operation.Kind.LaneOf(operation.InstallationId);
        if (!_lanes.TryGetValue(key, out var lane))
        {
            lane = new Lane(operation.Kind.Concurrency);
            _lanes.Add(key, lane);
        }

        return lane;
    }

    private void Pump()
    {
        foreach (var lane in _lanes.Values.Where(lane => !lane.AwaitsIsolation))
        {
            while (lane.Running.Count < lane.Concurrency && lane.Waiting.Count > 0)
            {
                var running = new Running(lane.Waiting[0], new CancellationTokenSource());
                lane.Waiting.RemoveAt(0);
                lane.Running.Add(running);
                _ = Task.Run(() => RunAsync(lane, running));
            }
        }
    }

    private async Task RunAsync(Lane lane, Running running)
    {
        try
        {
            var started = running.Operation with { State = OperationState.Running, StartedAt = time.GetUtcNow() };
            await SaveAsync([started], CancellationToken.None).ConfigureAwait(false);
            var (state, failure) = await ExecuteAsync(started, running.Cancellation.Token).ConfigureAwait(false);
            await SaveAsync([started with { State = state, FinishedAt = time.GetUtcNow(), Failure = failure }], CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                lane.Running.Remove(running);
                Pump();
            }
        }
    }

    private async Task<(OperationState State, Failure? Failure)> ExecuteAsync(Operation operation, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return (OperationState.Cancelled, null);
        }

        if (!work.TryGetValue(operation.Kind, out var execute))
        {
            return (OperationState.Failed, new Failure(FailureCode.NoWorkRegistered) { Subject = operation.Kind.Name });
        }

        try
        {
            var progress = new ThrottledProgress(time, value => ProgressChanged?.Invoke(operation.Id, value));
            await execute(operation, progress, cancellationToken).ConfigureAwait(false);
            return (OperationState.Succeeded, null);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested || exception is OperationDeclinedException)
        {
            return (OperationState.Cancelled, null);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return (OperationState.Failed, Failure.Of(exception));
        }
    }

    private async Task SaveAsync(IReadOnlyList<Operation> operations, CancellationToken cancellationToken, Action<WriteTransaction>? alongside = null)
    {
        if (operations.Count == 0)
        {
            return;
        }

        await writes.ExecuteAsync(batch =>
        {
            alongside?.Invoke(batch);
            foreach (var operation in operations)
            {
                log.Save(batch, operation);
            }
        }, cancellationToken).ConfigureAwait(false);

        foreach (var operation in operations)
        {
            Changed?.Invoke(operation);
        }
    }

    private sealed class Lane(int concurrency)
    {
        public int Concurrency { get; } = concurrency;

        public bool AwaitsIsolation { get; set; }

        public List<Operation> Waiting { get; } = [];

        public List<Running> Running { get; } = [];
    }

    private sealed record Running(Operation Operation, CancellationTokenSource Cancellation);

    private sealed class ThrottledProgress(TimeProvider time, Action<OperationProgress> publish) : IProgress<OperationProgress>
    {
        private readonly Lock _gate = new();
        private long? _lastPublished;
        private OperationPhase? _lastPhase;

        public void Report(OperationProgress value)
        {
            var now = time.GetTimestamp();
            lock (_gate)
            {
                if (_lastPublished is { } last && value.Phase == _lastPhase && time.GetElapsedTime(last, now) < ProgressInterval)
                {
                    return;
                }

                _lastPublished = now;
                _lastPhase = value.Phase;
            }

            publish(value);
        }
    }
}
