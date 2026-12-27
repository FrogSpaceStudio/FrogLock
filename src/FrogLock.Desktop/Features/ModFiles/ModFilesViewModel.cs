using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Core.Store;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModFiles;

public sealed partial class ModFilesViewModel : ObservableObject
{
    private readonly ILibraryStore _library;
    private readonly IDownloadStore _downloads;
    private readonly IInspectionStore _inspections;
    private readonly IBlobStore _blobs;
    private readonly IPackageWorker _worker;
    private readonly InstallFromProvider _install;
    private readonly SelectVariants _select;
    private readonly ApplyChosen _apply;
    private readonly ActivateDownloaded _activate;
    private readonly ComputeOverlaps _overlaps;
    private readonly OverlapState _overlapIndex;
    private readonly CancelDownload _cancel;
    private readonly ResumeDownload _resume;
    private readonly OperationQueue _queue;
    private readonly AppState _state;
    private readonly ILogger<ModFilesViewModel> _logger;
    private readonly IsolationState? _isolation;
    private readonly FileTiles _tiles;

    private Guid? _entryId;
    private ProviderItemId? _item;
    private ModProfile? _page;
    private ModFacts? _facts;
    private Task _painting = Task.CompletedTask;
    private bool _dirty;
    private bool _listening;

    public ModFilesViewModel(ILibraryStore library, IDownloadStore downloads, IInspectionStore inspections, IBlobStore blobs,
        IPackageWorker worker, InstallFromProvider install, SelectVariants select, ApplyChosen apply, ActivateDownloaded activate, ComputeOverlaps overlaps,
        OverlapState overlapIndex, CancelDownload cancel, ResumeDownload resume, OperationQueue queue, CurrentSettings settings, AppState state, ILogger<ModFilesViewModel> logger,
        IsolationState? isolation = null)
    {
        _library = library;
        _downloads = downloads;
        _inspections = inspections;
        _blobs = blobs;
        _worker = worker;
        _install = install;
        _select = select;
        _apply = apply;
        _activate = activate;
        _overlaps = overlaps;
        _overlapIndex = overlapIndex;
        _cancel = cancel;
        _resume = resume;
        _queue = queue;
        _state = state;
        _logger = logger;
        _isolation = isolation;
        _tiles = new FileTiles(settings, isolation);
    }

    public ObservableCollection<FileTile> Tiles { get; } = [];

    [ObservableProperty]
    public partial DownloadableFile? Recommended { get; private set; }

    [ObservableProperty]
    public partial string Hint { get; private set; } = "";

    [ObservableProperty]
    public partial string Count { get; private set; } = "";

    [ObservableProperty]
    public partial string? UsedLine { get; private set; }

    [ObservableProperty]
    public partial string? UsedLineRoom { get; private set; }

    [ObservableProperty]
    public partial string? OfferLine { get; private set; }

    [ObservableProperty]
    public partial bool OffersUpdate { get; private set; }

    [ObservableProperty]
    public partial string? Overlap { get; private set; }

    [ObservableProperty]
    public partial bool CanSwap { get; private set; }

    [ObservableProperty]
    public partial string? Footnote { get; private set; }

    [ObservableProperty]
    public partial string Note { get; private set; } = "";

    [ObservableProperty]
    public partial bool ShowsOnlyOne { get; private set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    public void Show(Guid? entryId, ProviderItemId? item, ModProfile? page = null)
    {
        var same = Shows(entryId, item);
        (_entryId, _item) = (entryId, item);
        if (!same)
        {
            Clear();
        }

        _page = page ?? _page;
        Listen(entryId is not null || item is not null);
        Loading = PaintAsync();
    }

    private bool Shows(Guid? entryId, ProviderItemId? item) => (entryId is not null && entryId == _entryId) || (item is not null && item == _item);

    private void Clear()
    {
        _page = null;
        _facts = null;
        Tiles.Clear();
        Recommended = null;
        Hint = "";
        Count = "";
        UsedLine = null;
        UsedLineRoom = null;
        OfferLine = null;
        OffersUpdate = false;
        Overlap = null;
        CanSwap = false;
        Footnote = null;
        Note = "";
        ShowsOnlyOne = false;
        Failure = null;
        _tiles.Forget();
    }

    private void Listen(bool listen)
    {
        if (listen == _listening)
        {
            return;
        }

        _listening = listen;
        if (listen)
        {
            _state.PropertyChanged += OnStateChanged;
            _queue.ProgressChanged += OnProgress;
            _overlapIndex.Changed += OnOverlapsIndexed;
            if (_isolation is not null)
            {
                _isolation.PropertyChanged += OnStateChanged;
            }
        }
        else
        {
            _state.PropertyChanged -= OnStateChanged;
            _queue.ProgressChanged -= OnProgress;
            _overlapIndex.Changed -= OnOverlapsIndexed;
            if (_isolation is not null)
            {
                _isolation.PropertyChanged -= OnStateChanged;
            }
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Snapshot) or nameof(IsolationState.Status) or nameof(IsolationState.IsChecking))
        {
            _ = PaintAsync();
        }
    }

    private void OnOverlapsIndexed() => _ = PaintAsync();

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() =>
        {
            var snapshot = _state.Snapshot;
            if (_facts is not { Item: { } item } facts || snapshot.Unfinished.FirstOrDefault(known => known.Id == operation) is not { } download
                || snapshot.DownloadOf(download)?.Source.Item != item)
            {
                return;
            }

            _tiles.Report(operation, progress);
            Put(facts);
        });

    private Task PaintAsync()
    {
        _dirty = true;
        if (_painting.IsCompleted)
        {
            _painting = PaintUntilCleanAsync();
        }

        return _painting;
    }

    private async Task PaintUntilCleanAsync()
    {
        while (_dirty)
        {
            _dirty = false;
            var (entryId, item, snapshot) = (_entryId, _item, _state.Snapshot);
            var facts = await ReadAsync(() => Read(entryId, item, snapshot));
            if (facts is not null && entryId == _entryId && item == _item)
            {
                _facts = facts;
                Put(facts);
            }
        }
    }

    private async Task<T?> ReadAsync<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return await Task.Run(read);
        }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
            or JsonException or FormatException)
        {
            ReadFailedLog(_logger, exception);
            return null;
        }
    }

    private ModFacts Read(Guid? entryId, ProviderItemId? item, AppSnapshot snapshot)
    {
        var entry = entryId is { } id ? _library.Find(id) : item is not null ? _library.FindInstalled(item) : null;
        var published = item ?? entry?.Release?.Item;
        return new ModFacts(published, entry, entry is null ? [] : OwnedBy(entry), published is null ? [] : _downloads.ForItem(published), OverlapOf(entry), snapshot);
    }

    private SetOverlap? OverlapOf(LibraryEntry? entry) =>
        entry?.Selection?.Sets is { Count: > 1 } chosen && _overlaps.Execute([.. chosen.Select(set => new LoadedSet(set.Id, set))]).Overlaps is [var first, ..] ? first : null;

    private List<OwnedFile> OwnedBy(LibraryEntry entry)
    {
        var installed = entry.Release?.Files ?? [];
        var owned = installed.Select(file => Owned(file.Id, file.Name, file.Size, file.Content)).ToList();
        owned.AddRange(entry.Packages.Where(package => installed.All(file => file.Content != package))
            .Select(package => Owned(null, NameOf(entry, package), null, package)));
        return owned;

        OwnedFile Owned(ProviderFileId? file, string name, long? size, Sha256 package)
        {
            var sets = entry.Sets.Where(set => entry.PackageOf(set) == package).ToList();
            var report = _inspections.FindReport(package, _worker.Inspector);
            return new OwnedFile(file, name, size ?? sets.Sum(set => set.Size), package, sets, [.. report?.Sets.Where(set => !set.IsComplete) ?? []],
                report, TrustDecision.StateOf(_inspections.DecisionsFor(package), _worker.Inspector));
        }
    }

    internal string? NameOf(Guid entryId, Sha256 package) =>
        _library.Find(entryId) is not { } entry || !entry.Packages.Contains(package) ? null
        : entry.Release?.Files.FirstOrDefault(file => file.Content == package)?.Name ?? NameOf(entry, package);

    private string NameOf(LibraryEntry entry, Sha256 package)
    {
        if (entry.Packages.Count == 1)
        {
            return Path.GetFileName(entry.Origin);
        }

        var origins = _blobs.ProvenanceOf(package);
        var own = origins.FirstOrDefault(known => known.Origin == entry.Origin)
            ?? origins.LastOrDefault(known => known.Origin.StartsWith(LibraryEntry.AdoptedPrefix, StringComparison.Ordinal));
        return own is not null ? Path.GetFileName(own.Origin)
            : entry.Sets.FirstOrDefault(set => entry.PackageOf(set) == package)?.Members[0].Label is [.., { Length: > 0 } inside] ? Path.GetFileName(inside)
            : package.Hex[..12];
    }

    private void Put(ModFacts facts)
    {
        var entry = facts.Entry;
        UpdateState? update = entry is { Release: not null } && _page is not null ? CheckForUpdates.Compare(entry, _page, _page.Freshness.SavedAt).State : null;
        var fromAnotherManager = entry?.Release is { CameFromAnotherManager: true };
        var showsOffer = entry is null || (!fromAnotherManager && update is UpdateState.UpToDate or UpdateState.NewVersion);
        var built = _tiles.Build(facts, _page, showsOffer);

        Recommended = built.Recommended;
        ShowsOnlyOne = built.IsOnlyOne;
        Merge(built.Tiles);
        Hint = entry is null ? Strings.ModFiles_HintOffered : Strings.ModFiles_HintOwned;
        var isPublished = facts.Item is not null;
        var knowsTotal = showsOffer || !isPublished;
        var inUse = built.Tiles.Count(tile => tile.State == FileTileState.InUse);
        Count = entry is null ? Localized.Format(Strings.ModFiles_CountOffered, built.Tiles.Count)
            : knowsTotal ? Localized.Format(Strings.ModFiles_Count, inUse, facts.Owned.Count, built.Tiles.Count)
            : Localized.Format(Strings.ModFiles_CountOwned, inUse, facts.Owned.Count);
        var used = built.Tiles.Count(tile => tile.IsOn);
        var chosen = (entry?.Selection?.Sets ?? []).Select(set => set.Id).ToHashSet();
        var allApproved = facts.Owned.All(file => file.Trust == TrustState.Approved || !file.Sets.Any(set => chosen.Contains(set.Id)));
        var counts = chosen.Count > 0 && allApproved;
        UsedLine = counts && used > 0 && built.Tiles.Count > 1 && knowsTotal ? Localized.Format(Strings.ModFiles_UsedLine, used, built.Tiles.Count) : null;
        UsedLineRoom = UsedLine ?? (counts && isPublished && !fromAnotherManager ? Localized.Format(Strings.ModFiles_UsedLine, used, built.Tiles.Count) : null);
        Footnote = showsOffer && built.Listed.Select(file => (file.ProviderAnalysis, file.ProviderAntivirus)).Distinct().ToList() is [({ } analysis, { } antivirus)]
            ? Localized.Format(Strings.ModDetail_GameBananaAnalysisGameBananaAntivirus, analysis, antivirus)
            : null;
        CanSwap = facts.Overlap is not null && entry?.Selection?.Sets.Count == 2;
        Overlap = facts.Overlap is not { } overlap ? null
            : CanSwap ? Localized.Format(Strings.ModFiles_Overlap, TitleOf(built.Tiles, entry!, overlap.Winner))
            : Localized.Format(Strings.ModFiles_OverlapOfSeveral, TitleOf(built.Tiles, entry!, overlap.Winner), TitleOf(built.Tiles, entry!, overlap.Loser));
        Note = entry is null ? built.Recommended is not null && built.Listed.Count > 1 ? Strings.ModFiles_NoteOffered : ""
            : built.IsOnlyOne ? ""
            : entry.Selection is not null ? Strings.ModFiles_Note
            : built.Tiles.Any(tile => tile.CanSwitch || tile.Variants.Any(variant => variant.CanSwitch)) ? Localized.Format(Strings.ModFiles_NoteWaiting, facts.Owned.Count)
            : "";
        OffersUpdate = !fromAnotherManager && update == UpdateState.OfferChanged;
        OfferLine = fromAnotherManager ? Strings.ModFiles_FromAnotherManager
            : OffersUpdate ? Strings.ModFiles_OfferChanged
            : null;
    }

    private static string TitleOf(IReadOnlyList<FileTile> tiles, LibraryEntry entry, Guid setId)
    {
        var tile = tiles.First(tile => tile.Package == entry.PackageOf(entry.Sets.First(set => set.Id == setId)));
        return tile.Variants.FirstOrDefault(variant => variant.SetId == setId) is not { } variant ? tile.Title
            : tiles.Count == 1 ? variant.Name
            : $"{tile.Title} · {variant.Name}";
    }

    private void Merge(IReadOnlyList<FileTile> tiles)
    {
        for (var index = 0; index < tiles.Count; index++)
        {
            var at = index;
            while (at < Tiles.Count && !Tiles[at].IsSameFile(tiles[index]))
            {
                at++;
            }

            if (at == Tiles.Count)
            {
                Tiles.Insert(index, tiles[index]);
                continue;
            }

            if (at != index)
            {
                Tiles.Move(at, index);
            }

            Tiles[index].Take(tiles[index]);
        }

        while (Tiles.Count > tiles.Count)
        {
            Tiles.RemoveAt(Tiles.Count - 1);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudieron leer los archivos del mod")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception);
}
