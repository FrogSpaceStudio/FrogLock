using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Threading;
using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Vive lo que la app; la espera no tiene temporizador propio.")]
internal sealed class ConfigSaves
{
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(800);

    private readonly ConfigWork _work;
    private readonly InstallationState _installations;
    private readonly OperationQueue _queue;
    private readonly IOperationLog _log;
    private readonly TimeProvider _time;
    private readonly Func<bool> _canSave;
    private readonly Action<Operation, ConfigOutcome?> _ended;
    private readonly Func<Task> _read;
    private readonly Action _show;

    private readonly HashSet<Guid> _running = [];
    private readonly HashSet<Guid> _seenEnd = [];

    private int _version;
    private CancellationTokenSource? _waiting;
    private Task _editing = Task.CompletedTask;
    private Task _saving = Task.CompletedTask;

    public ConfigSaves(ConfigWork work, InstallationState installations, OperationQueue queue, IOperationLog log, TimeProvider time,
        Func<bool> canSave, Action<Operation, ConfigOutcome?> ended, Func<Task> read, Action show)
    {
        _work = work;
        _installations = installations;
        _queue = queue;
        _log = log;
        _time = time;
        _canSave = canSave;
        _ended = ended;
        _read = read;
        _show = show;
        queue.Changed += operation =>
        {
            if (operation.Kind == work.Kind)
            {
                Dispatcher.UIThread.Post(() => _ = FollowAsync(operation));
            }
        };
    }

    public bool IsWaiting => _waiting is not null;

    public bool IsRunning => _running.Count > 0;

    public Failure? NotSaved { get; private set; }

    public static string PathOf(string keptAt) => string.Join(", ", keptAt.Split(", ").Select(path => $"game\\citadel\\{path.Replace('/', '\\')}"));

    public T Track<T>(T edit)
        where T : Task
    {
        _editing = Task.WhenAll(_editing, edit);
        return edit;
    }

    public void Changed() => _version++;

    public void Forgive() => NotSaved = null;

    public void Forget()
    {
        StopWaiting();
        _running.Clear();
        NotSaved = null;
    }

    public void SaveLater()
    {
        StopWaiting();
        var waiting = _waiting = new CancellationTokenSource();
        _show();
        _ = SaveLaterAsync(waiting.Token);
    }

    public void StopWaiting()
    {
        _waiting?.Cancel();
        _waiting = null;
    }

    public async Task FlushAsync()
    {
        await _editing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (IsWaiting)
        {
            StopWaiting();
            await SaveAsync(ConfigWork.Save);
        }

        await _saving;
    }

    public Task<bool> SaveAsync(string input)
    {
        var saving = SaveCoreAsync(input);
        _saving = saving;
        return saving;
    }

    public async Task<bool> ReadAsync<TReading>(Func<InstallationPorts, Guid, TReading> read, Action<TReading?, Exception?> take)
        where TReading : class
    {
        while (_installations is { Selected: { } selected, Ports: { } ports })
        {
            var version = _version;
            TReading? reading = null;
            Exception? error = null;
            try
            {
                reading = await Task.Run(() => read(ports, selected.Id));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
            {
                error = exception;
            }

            if (_installations.Selected == selected && _version == version)
            {
                take(reading, error);
                return true;
            }
        }

        return false;
    }

    private async Task SaveLaterAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Delay, _time, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (!cancellationToken.IsCancellationRequested)
        {
            StopWaiting();
            await SaveAsync(ConfigWork.Save);
        }
    }

    private async Task<bool> SaveCoreAsync(string input)
    {
        if (_installations.InstallationId is not { } installation || !_canSave())
        {
            await _read();
            return false;
        }

        var isQueued = true;
        if (input == ConfigWork.Save && _log.Unfinished().FirstOrDefault(operation => operation.Kind == _work.Kind
                && operation.State == OperationState.Queued && operation.InstallationId == installation) is { } queued)
        {
            _running.Add(queued.Id);
        }
        else
        {
            var asking = Guid.CreateVersion7();
            _running.Add(asking);
            _show();
            try
            {
                var operation = await _queue.EnqueueAsync(_work.Kind, installation, input, CancellationToken.None);
                if (!_seenEnd.Contains(operation.Id) && _installations.InstallationId == installation)
                {
                    _running.Add(operation.Id);
                }
            }
            catch (InvalidOperationException)
            {
                isQueued = false;
            }
            finally
            {
                _running.Remove(asking);
            }
        }

        _show();
        return isQueued;
    }

    private async Task FollowAsync(Operation operation)
    {
        var outcome = operation.State is OperationState.Queued or OperationState.Running ? null : _work.TakeOutcome(operation.Id);
        if (operation.State == OperationState.Interrupted)
        {
            return;
        }

        var isSelected = operation.InstallationId == _installations.InstallationId;
        if (operation.State is OperationState.Queued or OperationState.Running)
        {
            if (isSelected)
            {
                _running.Add(operation.Id);
                _show();
            }

            return;
        }

        if (!isSelected)
        {
            _ended(operation, outcome);
            return;
        }

        _seenEnd.Add(operation.Id);
        NotSaved = operation.State == OperationState.Failed ? operation.Failure ?? _work.WriteFailed : null;
        _ended(operation, outcome);

        await _read();
        _running.Remove(operation.Id);
        _show();
    }
}
