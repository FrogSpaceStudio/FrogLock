using System.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

public sealed partial class OverlapState(IndexVpkSets index, AppState state, IsolationState isolation, ILogger<OverlapState> logger)
{
    private readonly Dictionary<Sha256, Failure> _failed = [];
    private CancellationToken _shutdown;
    private bool _started;
    private bool _running;
    private bool _dirty;

    public event Action? Changed;

    internal Task Indexing { get; private set; } = Task.CompletedTask;

    public Failure? FailureOf(VpkSet vpkSet) => _failed.GetValueOrDefault(IndexVpkSets.DirectoryOf(vpkSet));

    public void Start(CancellationToken shutdown)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _shutdown = shutdown;
        state.PropertyChanged += OnChanged;
        isolation.PropertyChanged += OnChanged;
        Request();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Snapshot) or nameof(IsolationState.Status))
        {
            Request();
        }
    }

    private void Request()
    {
        if (_running)
        {
            _dirty = true;
            return;
        }

        Indexing = RunAsync();
    }

    private async Task RunAsync()
    {
        _running = true;
        try
        {
            do
            {
                _dirty = false;
                if (!isolation.IsAvailable || _shutdown.IsCancellationRequested)
                {
                    return;
                }

                var sets = state.Snapshot.Entries.SelectMany(entry => entry.Sets).Where(set => !_failed.ContainsKey(IndexVpkSets.DirectoryOf(set))).ToList();
                var result = await Task.Run(() => index.ExecuteAsync(sets, _shutdown), _shutdown);
                foreach (var (directory, reason) in result.Failed)
                {
                    _failed[directory] = reason;
                    NotIndexedLog(logger, directory.Hex, reason.ToString());
                }

                if (result.Indexed > 0 || result.Failed.Count > 0)
                {
                    Changed?.Invoke();
                }
            }
            while (_dirty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (IsolationUnavailableException)
        {
            isolation.Refresh();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            IndexingFailedLog(logger, exception);
        }
        finally
        {
            _running = false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo indexar el VPK {Directory}: {Reason}")]
    private static partial void NotIndexedLog(ILogger logger, string directory, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la indexación de fondo de los VPK")]
    private static partial void IndexingFailedLog(ILogger logger, Exception exception);
}
