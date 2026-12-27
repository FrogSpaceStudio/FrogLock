using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Downloads;
using FrogLock.Core.Launch;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

public sealed record AppSnapshot(
    IReadOnlyList<LibraryEntry> Entries,
    IReadOnlyDictionary<Guid, EntryFacts> Facts,
    BaseState? Observed,
    DateTimeOffset? ObservedAt,
    ProfilePlan? Plan,
    MountCheck? Mounts,
    IReadOnlyList<Operation> Unfinished,
    IReadOnlyList<Operation> Recent,
    IReadOnlyDictionary<Guid, DownloadJob> Downloads)
{
    public static AppSnapshot Empty { get; } = new([], new Dictionary<Guid, EntryFacts>(), null, null, null, null, [], [], new Dictionary<Guid, DownloadJob>());

    public IReadOnlyList<Profile> Profiles { get; init; } = [];

    public Profile? Chosen { get; init; }

    public InGameProfile InGame { get; init; } = new InGameProfile.NotChecked();

    public IReadOnlyDictionary<Guid, int> ModCounts { get; init; } = new Dictionary<Guid, int>();

    public PendingRemount? Retired { get; init; }

    public DownloadJob? DownloadOf(Operation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation.Kind == OperationKind.Download && Guid.TryParseExact(operation.Input, "D", out var id) ? Downloads.GetValueOrDefault(id) : null;
    }

    public int PendingEntries => Facts.Values.Count(facts => facts.Pending is PendingChange.Add or PendingChange.Remove or PendingChange.Move);

    public bool IsDeploying => Unfinished.Any(operation => ChangesMods(operation) && operation.Kind != OperationKind.Launch);

    public bool IsWriting => Unfinished.Any(operation => ChangesMods(operation) && operation.State == OperationState.Running);

    internal static bool ChangesMods(Operation operation) =>
        operation.Kind.WritesGame && operation.Kind != OperationKind.Autoexec && operation.Kind != OperationKind.ConVars;

    public IReadOnlyList<Operation> FailedOperations { get; init; } = [];

    public IReadOnlyList<DownloadJob> PausedDownloads { get; init; } = [];

    public IReadOnlySet<ProviderItemId> FailedDownloadItems { get; init; } = new HashSet<ProviderItemId>();

    public IReadOnlyList<LibraryEntry> ReviewRequired =>
        [.. Entries.Where(entry => Facts.TryGetValue(entry.Id, out var facts) && facts.CannotChoose == ChoiceBlock.ReviewRequired)];

    public int AttentionCount => FailedOperations.Count(operation => !operation.Kind.WritesGame) + ReviewRequired.Count;

    public int GameAttentionCount => FailedOperations.Count(operation => operation.Kind.WritesGame);
}

public sealed partial class AppState : ObservableObject
{
    private const int RecentOperations = 100;

    private readonly InstallationState _installations;
    private readonly ILibraryStore _library;
    private readonly IProfileStore _profiles;
    private readonly ReadEntryFacts _facts;
    private readonly ReadInGameProfile _inGame;
    private readonly PlanProfile _planner;
    private readonly CheckMounts _mounts;
    private readonly IOperationLog _log;
    private readonly IDownloadStore _downloads;
    private readonly TimeProvider _time;
    private readonly ILogger<AppState> _logger;
    private bool _running;
    private bool _dirty;

    public AppState(InstallationState installations, ILibraryStore library, IProfileStore profiles, ReadEntryFacts facts, ReadInGameProfile inGame, PlanProfile planner,
        CheckMounts mounts, IOperationLog log, IDownloadStore downloads, OperationQueue queue, TimeProvider time, ILogger<AppState> logger)
    {
        _downloads = downloads;
        _mounts = mounts;
        _installations = installations;
        _library = library;
        _profiles = profiles;
        _facts = facts;
        _inGame = inGame;
        _planner = planner;
        _log = log;
        _time = time;
        _logger = logger;
        installations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstallationState.Selected))
            {
                Refresh();
            }
        };
        queue.Changed += _ => Dispatcher.UIThread.Post(Refresh);
    }

    [ObservableProperty]
    public partial AppSnapshot Snapshot { get; private set; } = AppSnapshot.Empty;

    internal Task Refreshing { get; private set; } = Task.CompletedTask;

    public void Refresh()
    {
        if (_running)
        {
            _dirty = true;
            return;
        }

        Refreshing = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _running = true;
        try
        {
            do
            {
                _dirty = false;
                var installationId = _installations.InstallationId;
                var ports = _installations.Ports;
                Snapshot = await Task.Run(() => Read(installationId, ports));
            }
            while (_dirty);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ReadFailedLog(_logger, exception);
        }
        finally
        {
            _running = false;
        }
    }

    private AppSnapshot Read(string? installationId, InstallationPorts? ports)
    {
        var unfinished = _log.Unfinished();
        BaseState? observed = null;
        DateTimeOffset? observedAt = null;
        if (ports is not null)
        {
            try
            {
                observed = ports.Tree.Observe(_installations.ReadBuild());
                observedAt = _time.GetUtcNow();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ObserveFailedLog(_logger, exception);
            }
        }

        PendingRemount? retired = null;
        if (ports is not null)
        {
            try
            {
                retired = ports.Remounts.Read();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                RetiredUnreadableLog(_logger, exception);
            }
        }

        var listed = _facts.Execute(observed);
        var facts = listed.ToDictionary(fact => fact.EntryId);
        var chosen = _profiles.Current();
        var profiles = _profiles.Profiles();
        var plan = installationId is not null && observed is not null && chosen is not null ? _planner.Execute(installationId, observed) : null;
        var mounts = observed is null ? null : _mounts.Execute(observed);
        var recent = _log.Recent(RecentOperations);
        unfinished = [.. unfinished, .. recent.Where(operation => operation.State is OperationState.Queued or OperationState.Running)
            .Reverse().ExceptBy(unfinished.Select(operation => operation.Id), operation => operation.Id)];
        var failed = _log.Unresolved();
        var active = _downloads.Active().ToDictionary(job => job.Id);
        var downloads = unfinished.Concat(recent).Concat(failed)
            .Where(operation => operation.Kind == OperationKind.Download && Guid.TryParseExact(operation.Input, "D", out _))
            .Select(operation => Guid.ParseExact(operation.Input, "D"))
            .Distinct()
            .Select(id => active.GetValueOrDefault(id) ?? _downloads.Find(id))
            .OfType<DownloadJob>()
            .ToDictionary(job => job.Id);
        return new AppSnapshot(_library.Entries(), facts, observed, observedAt, plan, mounts, unfinished, recent, downloads)
        {
            Profiles = profiles,
            Chosen = chosen,
            InGame = _inGame.Execute(listed, observed, chosen?.Id),
            ModCounts = profiles.ToDictionary(profile => profile.Id, profile => _profiles.Draft(profile.Id).Entries.Count),
            Retired = retired,
            FailedOperations = failed,
            PausedDownloads = _downloads.Paused(),
            FailedDownloadItems = active.Values.Where(job => job.State == DownloadState.Failed).Select(job => job.Source.Item).ToHashSet(),
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer el árbol administrado de la instalación elegida")]
    private static partial void ObserveFailedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer el registro de una partida sin addons")]
    private static partial void RetiredUnreadableLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer el estado de la biblioteca")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception);
}
