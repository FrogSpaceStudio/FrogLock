using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Dependencies;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Activity;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.ModDetail;

public enum ModDetailPhase
{
    Loading,
    Ready,
    Failed,
}

public sealed record FileRow(string Name, string Size, string Added, string ProviderChecks, string? Md5);

public sealed record FactRow(string? Label, string Value)
{
    public static FactRow Of(string fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        var at = fact.IndexOf(": ", StringComparison.Ordinal);
        return at <= 0 ? new FactRow(null, fact) : new FactRow(fact[..at], fact[(at + 2)..]);
    }
}

public enum ContentTabKind
{
    Description,
    Credits,
    Files,
    License,
}

public sealed partial class ContentTab(ContentTabKind kind, string text) : ObservableObject
{
    public ContentTabKind Kind { get; } = kind;

    public string Text { get; } = text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    public partial string? Count { get; set; }

    public bool HasCount => Count is not null;
}

public enum ChangeTone
{
    Neutral,
    Added,
    Improved,
    Fixed,
    Removed,
}

public sealed record AuthorRow(string Name, string Role, ThumbnailSource? Avatar)
{
    public string Initials => Formats.Initials(Name) is { Length: > 0 } initials ? initials : "?";
}

public sealed record ChangeRow(string Kind, string Text, ChangeTone Tone = ChangeTone.Neutral)
{
    public bool HasKind => Kind.Length > 0;

    public bool IsAdded => Tone == ChangeTone.Added;

    public bool IsImproved => Tone == ChangeTone.Improved;

    public bool IsFixed => Tone == ChangeTone.Fixed;

    public bool IsRemoved => Tone == ChangeTone.Removed;
}

public sealed record UpdateRow(string? Version, string Date, string Title, IReadOnlyList<ChangeRow> Changes)
{
    public bool HasVersion => Version is not null;

    public bool HasTitle => Title.Length > 0;
}

public enum DownloadStage
{
    Unavailable,

    Ready,

    InProgress,

    Installed,

    UpdateAvailable,
}

public sealed record RequirementRow(string Name, StatusKind Kind, string StateText, ProviderItemId? Item)
{
    public bool CanOpen => Item is not null && Kind != StatusKind.Prepared;

    public string AccessibleName => Localized.Format(Strings.ModDetail_Requirement, Name, StateText);
}

public sealed record DownloadResult(string Text, StatusKind Kind);

public sealed record GalleryImage(int Index, ThumbnailSource? Thumbnail, string Name);

public sealed partial class ModDetailViewModel(
    ProviderItemId item,
    GetModDetail detail,
    CatalogAccess access,
    INavigator navigator,
    InstallFromProvider install,
    CurrentSettings settings,
    AppState state,
    IsolationState? isolation,
    Overlays overlays,
    UpdateChecks updates,
    ResolveRequirements requirements,
    RequestThumbnail? thumbnails = null,
    GetCardFacts? cardFacts = null,
    GetModUpdates? modUpdates = null,
    OperationQueue? queue = null,
    CancelDownload? cancelDownload = null) : ScreenViewModel
{
    private readonly DateTimeOffset _visitedAt = DateTimeOffset.UtcNow;
    private string? _requestFailure;
    private string? _pageFailure;

    private readonly Dictionary<Guid, OperationProgress> _progress = [];
    private readonly DownloadRate _rate = new();

    private IReadOnlyList<CatalogImage> _images = [];
    private bool _blur;

    private CancellationToken _loads;

    public ProviderItemId Item => item;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsReady), nameof(IsFailed))]
    public partial ModDetailPhase Phase { get; private set; } = ModDetailPhase.Loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureText))]
    public partial CatalogFailure? Failure { get; private set; }

    public string? FailureText => Failure is { } failure ? FailureTexts.Catalog(failure) : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Byline), nameof(Facts), nameof(VersionText), nameof(MoreFacts), nameof(Files),
        nameof(HasLicense), nameof(HasFiles), nameof(Hashes), nameof(HasHashes), nameof(Status), nameof(Notice), nameof(IsTruncated),
        nameof(Requirements), nameof(HasRequirements), nameof(Author), nameof(CategoryPath), nameof(HasCategory), nameof(IsAdult), nameof(LikesText),
        nameof(DownloadsText), nameof(ViewsText), nameof(HasLikes), nameof(HasDownloads), nameof(HasViews), nameof(HasStats), nameof(FileCount),
        nameof(Submitter), nameof(HasSubmitter), nameof(People), nameof(CollaboratorsText), nameof(HasCollaborators), nameof(PublishedText), nameof(UpdatedText), nameof(TagText), nameof(IsHeroTag))]
    public partial Core.Catalog.ModDetail? Detail { get; private set; }

    private IReadOnlyList<AuthorRow> _authors = [];

    partial void OnDetailChanging(Core.Catalog.ModDetail? value)
    {
        _authors = value is null ? [] : AuthorsOf(value.Profile);
        ContentTabs[1].Count = value is null ? null : Formats.Count(_authors.Count);
        ContentTabs[2].Count = value is null ? null : Formats.Count(value.Profile.Release.Files.Count);
        SelectedTab ??= ContentTabs[0];
    }

    partial void OnTagChanged(CatalogTag? value) =>
        HeroIcon = value?.HeroIcon is { } icon && thumbnails is not null ? new ThumbnailSource(thumbnails, icon, ThumbnailSpec.Icon) : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagText), nameof(IsHeroTag), nameof(HasCategory))]
    public partial CatalogTag? Tag { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChangelog), nameof(LatestUpdate), nameof(HasLatestUpdate), nameof(LatestUpdateLabel), nameof(UpdatesShownText))]
    public partial IReadOnlyList<UpdateRow> Updates { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGallery))]
    public partial IReadOnlyList<GalleryImage> Gallery { get; private set; } = [];

    public bool HasGallery => Gallery.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImageCounter), nameof(GalleryName))]
    [NotifyCanExecuteChangedFor(nameof(PreviousImageCommand), nameof(NextImageCommand))]
    public partial GalleryImage? SelectedImage { get; set; }

    partial void OnSelectedImageChanged(GalleryImage? value)
    {
        if (value is not null)
        {
            ShowImage(value.Index);
        }
    }

    public string? ImageCounter => HasGallery && SelectedImage is { } shown
        ? Localized.Format(Strings.ModDetail_ImageCounter, shown.Index + 1, Gallery.Count)
        : null;

    public string GalleryName => SelectedImage is { } shown ? $"{Strings.ModDetail_Gallery}. {shown.Name}" : Strings.ModDetail_Gallery;

    private bool CanShowPrevious => SelectedImage is { Index: > 0 };

    private bool CanShowNext => SelectedImage is { } shown && shown.Index < Gallery.Count - 1;

    [RelayCommand(CanExecute = nameof(CanShowPrevious))]
    private void PreviousImage() => SelectedImage = Gallery[SelectedImage!.Index - 1];

    [RelayCommand(CanExecute = nameof(CanShowNext))]
    private void NextImage() => SelectedImage = Gallery[SelectedImage!.Index + 1];

    [ObservableProperty]
    public partial ThumbnailSource? Hero { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? HeroPreview { get; private set; }

    [ObservableProperty]
    public partial string? HeroPlaceholder { get; private set; }

    public bool IsLoading => Phase == ModDetailPhase.Loading;

    public bool IsReady => Phase == ModDetailPhase.Ready;

    public bool IsFailed => Phase == ModDetailPhase.Failed;

    public bool IsSample => access.IsSample;

    public string Title => Detail?.Profile.Item.Name ?? Strings.ModDetail_ModPage;

    public string? Byline => Detail?.Profile.Item is { } shown
        ? string.Join(" · ", new[] { shown.Author ?? Strings.Common_AuthorNotAvailable, shown.Category?.Name, "GameBanana" }.OfType<string>())
        : null;

    public string? Author => Detail?.Profile.Item is { } shown ? shown.Author ?? Strings.Common_AuthorNotAvailable : null;

    public string? CategoryPath => Detail?.Profile.Item is not { } shown ? null
        : shown.Root is { } root && shown.Category is { } leaf ? $"{root.Name} › {leaf.Name}" : shown.Category?.Name;

    public string? TagText => Tag is { } tag ? tag.Hero ?? Explore.CatalogCard.KindText(tag.Kind)
        : _tagUnknown ? Detail?.Profile.Item.Category?.Name : null;

    private bool _tagUnknown;

    public bool HasCategory => TagText is not null;

    public bool IsHeroTag => Tag?.Hero is not null;

    [ObservableProperty]
    public partial ThumbnailSource? HeroIcon { get; private set; }

    public AuthorRow? Submitter => _authors.Count > 0 ? _authors[0] : null;

    public bool HasSubmitter => Submitter is not null;

    public IReadOnlyList<AuthorRow> People => _authors;

    public bool HasCollaborators => _authors.Count > 1;

    public string? CollaboratorsText => (_authors.Count - 1) switch
    {
        <= 0 => null,
        1 => Strings.ModDetail_OneCollaborator,
        var rest => Localized.Format(Strings.ModDetail_Collaborators, rest),
    };

    public IReadOnlyList<ContentTab> ContentTabs { get; } =
    [
        new(ContentTabKind.Description, Strings.ModDetail_Description),
        new(ContentTabKind.Credits, Strings.ModDetail_Credits),
        new(ContentTabKind.Files, Strings.Common_Files3),
        new(ContentTabKind.License, Strings.ModDetail_License),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDescription), nameof(ShowsCredits), nameof(ShowsFiles), nameof(ShowsLicense))]
    public partial ContentTab? SelectedTab { get; set; }

    public bool ShowsDescription => SelectedTab is null or { Kind: ContentTabKind.Description };

    public bool ShowsCredits => SelectedTab is { Kind: ContentTabKind.Credits };

    [RelayCommand]
    private void ShowCredits() => SelectedTab = ContentTabs[1];

    public bool ShowsFiles => SelectedTab is { Kind: ContentTabKind.Files };

    public bool ShowsLicense => SelectedTab is { Kind: ContentTabKind.License };

    [ObservableProperty]
    public partial DescriptionImages? DescriptionImages { get; private set; }

    public string PublishedText => Detail?.Profile.Item.Added is { } added ? Formats.LongDate(added) : Strings.ModDetail_NotAvailable;

    public string UpdatedText => (Detail?.Profile.Item.Updated ?? Detail?.Profile.Item.Added) is { } updated ? Formats.LongDate(updated) : Strings.ModDetail_NotAvailable;

    public bool HasChangelog => Updates.Count > 0;

    public UpdateRow? LatestUpdate => Updates.Count > 0 ? Updates[0] : null;

    public bool HasLatestUpdate => LatestUpdate is not null;

    public string? LatestUpdateLabel => LatestUpdate is { } latest
        ? latest.Version is { } version ? Localized.Format(Strings.ModDetail_LatestUpdate, version) : Strings.ModDetail_LatestUpdateUnnumbered
        : null;

    public string? UpdatesShownText => Detail?.Profile.UpdatesCount is { } total && total > Updates.Count && Updates.Count > 0
        ? Localized.Format(Strings.ModDetail_UpdatesShown, Updates.Count, total)
        : null;

    public bool IsAdult => Detail?.Profile.Item.Rating == ContentRating.Adult;

    public string? LikesText => Detail?.Profile.Item.Metrics.Likes is { } likes ? Formats.Count(likes) : null;

    public string? DownloadsText => Detail?.Profile.Item.Metrics.Downloads is { } downloads ? Formats.Count(downloads) : null;

    public string? ViewsText => Detail?.Profile.Item.Metrics.Views is { } views ? Formats.Count(views) : null;

    public bool HasLikes => LikesText is not null;

    public bool HasDownloads => DownloadsText is not null;

    public bool HasViews => ViewsText is not null;

    public bool HasStats => HasLikes || HasDownloads || HasViews;

    public string FileCount => Formats.Count(Detail?.Profile.Release.Files.Count ?? 0);

    public string? Status => Detail?.Profile switch
    {
        { IsObsolete: true } profile => Localized.Format(Strings.ModDetail_TheAuthorMarkedItAs, (profile.HasUpdates ? " " + UpdatesText(profile) : "")),
        { HasUpdates: true } profile => UpdatesText(profile),
        _ => null,
    };

    public string? VersionText => Detail is null ? null : Detail.Profile.Release.Version ?? Strings.ModDetail_NotDeclared;

    public IReadOnlyList<string> Facts => Detail?.Profile is not { } profile
        ? []
        :
        [
            Localized.Format(Strings.ModDetail_ViewsOnGameBanana, Metric(profile.Item.Metrics.Views)),
            Localized.Format(Strings.ModDetail_Rating, (profile.Item.Rating == ContentRating.Adult ? Strings.ModDetail_AdultContentAccordingToGameBanana : Strings.Common_Unrated)),
        ];

    public IReadOnlyList<FactRow> MoreFacts => [.. Facts.Select(FactRow.Of)];

    public IReadOnlyList<FileRow> Files => Detail?.Profile.Release.Files
        .OrderByDescending(file => file.Added)
        .Select(file => new FileRow(
            file.Name,
            Formats.Size(file.Size),
            file.Added is { } added ? Localized.Format(Strings.ModDetail_UploadedOn, Formats.LongDate(added)) : Strings.Common_DateNotAvailable,
            Localized.Format(Strings.ModDetail_GameBananaAnalysisGameBananaAntivirus, file.ProviderAnalysis ?? Strings.ModDetail_NotAvailable, file.ProviderAntivirus ?? Strings.ModDetail_NotAvailable),
            file.Md5Hint is { } md5 ? Localized.Format(Strings.ModDetail_MD5AccordingToGameBanana, md5) : null))
        .ToList() ?? [];

    public bool HasLicense => Detail is { License.IsEmpty: false };

    public IReadOnlyList<RequirementRow> Requirements => Detail?.Profile.Requirements is { Count: > 0 } declared
        ? [.. requirements.Execute(declared).Select(requirement => requirement.State switch
        {
            RequirementState.Installed => new RequirementRow(requirement.Declared.Name, StatusKind.Prepared, Strings.ModDetail_InYourLibrary, requirement.Declared.Item),
            RequirementState.Missing => new RequirementRow(requirement.Declared.Name, StatusKind.MissingContent, Strings.ModDetail_MissingFromYourLibrary, requirement.Declared.Item),
            _ => new RequirementRow(requirement.Declared.Name, StatusKind.Unchecked, Strings.ModDetail_CannotCheckLinkOutsideGameBanana, null),
        })]
        : [];

    public bool HasRequirements => Requirements.Count > 0;

    public bool HasFiles => Detail is { Profile.Release.Files.Count: > 0 };

    public IReadOnlyList<FileRow> Hashes => [.. Files.Where(file => file.Md5 is not null)];

    public bool HasHashes => Hashes.Count > 0;

    public bool IsTruncated => Detail is { Description.IsTruncated: true };

    public ProviderPage? Page => access.PageOf(item);

    public string? PageAddress => Page?.Address.AbsoluteUri;

    public bool ShowsAddress => _pageFailure is not null && PageAddress is not null;

    public bool CanOpenPage => Page is not null;

    public string? PageReason => Page is null ? Strings.ModDetail_SampleDataHasNoGameBananaPage : _pageFailure;

    public Func<ProviderPage, Task<bool>>? OpenPage { get; set; }

    public DownloadStage Stage
    {
        get
        {
            var snapshot = state.Snapshot;
            if (Installed(snapshot) is { } entry)
            {
                return entry.Staged is not null || updates.For(entry.Id) is { IsAvailable: true } ? DownloadStage.UpdateAvailable : DownloadStage.Installed;
            }

            if (snapshot.Unfinished.Any(operation => snapshot.DownloadOf(operation)?.Source.Item == item))
            {
                return DownloadStage.InProgress;
            }

            return Detail is not { Profile.Release.Files.Count: > 0 }
                || OnlyRar
                || !settings.Allows(DataFlow.GameBananaDownloads)
                || Detail.Profile.Freshness.IsFallback
                || isolation?.ImportBlockedReason is not null ? DownloadStage.Unavailable : DownloadStage.Ready;
        }
    }

    private bool OnlyRar => Detail is { Profile.Release.Files: { Count: > 0 } files } && files.All(file => file.IsRar);

    public string DownloadText => Stage switch
    {
        DownloadStage.Installed => Strings.ModDetail_ViewInLibrary,
        DownloadStage.UpdateAvailable => Strings.ModDetail_Update,
        DownloadStage.InProgress => ProgressLabel ?? Strings.ModDetail_Download,
        _ when Detail?.Profile.Release.Files.Count > 1 => Strings.ModDetail_ChooseFiles,
        DownloadStage.Ready when IsPaused(state.Snapshot) => Strings.Downloads_Resume,
        _ => Strings.ModDetail_Download,
    };

    private bool IsPaused(AppSnapshot snapshot) => snapshot.PausedDownloads.Any(job => job.Source.Item == item);

    public bool CanDownload => Stage is DownloadStage.Ready or DownloadStage.Installed or DownloadStage.UpdateAvailable;

    public bool IsDownloading => Stage == DownloadStage.InProgress;

    private Operation? ShownDownload(AppSnapshot snapshot)
    {
        var mine = snapshot.Unfinished.Where(operation => snapshot.DownloadOf(operation)?.Source.Item == item).ToList();
        return mine.FirstOrDefault(operation => operation.State == OperationState.Running) ?? mine.FirstOrDefault();
    }

    private (string Label, double Fraction, string? Figures, string? Note)? Progress()
    {
        var snapshot = state.Snapshot;
        if (ShownDownload(snapshot) is not { } operation)
        {
            return null;
        }

        if (operation.State != OperationState.Running)
        {
            return (Strings.Activity_Queued, 0, null, null);
        }

        if (!_progress.TryGetValue(operation.Id, out var progress))
        {
            return (Strings.Activity_Downloading, 0, null, null);
        }

        return progress.Phase switch
        {
            OperationPhase.Downloading when progress.Total > 0 => (
                Localized.Format(Strings.ModDetail_DownloadingPercent, (int)Math.Floor(Math.Clamp((double)progress.Completed / progress.Total, 0, 1) * 100)),
                Math.Clamp((double)progress.Completed / progress.Total, 0, 1),
                _rate.Figures(operation.Id, progress), null),
            OperationPhase.Waiting => (Strings.Activity_Waiting, 0,
                progress.Until is { } retryAt ? Localized.Format(Strings.Activity_RetryingAt, Formats.Time(retryAt)) : null, null),
            OperationPhase.ProviderLimited => (Strings.Activity_Waiting, 0,
                progress.Until is { } until ? Localized.Format(Strings.Activity_AsksYouToWaitUntil, item.Provider, Formats.Time(until)) : null, null),
            OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving =>
                (Strings.ModDetail_CheckingTheMod, 1, null, Strings.ModDetail_CheckingExplains),
            _ => (Strings.Activity_Downloading, 0, null, null),
        };
    }

    public string? ProgressLabel => Progress()?.Label;

    public double ProgressFraction => Progress()?.Fraction ?? 0;

    public string? ProgressFigures => Progress()?.Figures;

    public string? ProgressNote => Progress()?.Note;

    [RelayCommand(CanExecute = nameof(IsDownloading))]
    private async Task CancelDownloadAsync()
    {
        var snapshot = state.Snapshot;
        if (cancelDownload is null || ShownDownload(snapshot) is not { } operation || snapshot.DownloadOf(operation) is not { } job)
        {
            return;
        }

        await cancelDownload.ExecuteAsync(job.Id, _loads);
        state.Refresh();
    }

    public string? DownloadReason => Stage switch
    {
        DownloadStage.Ready or DownloadStage.InProgress or DownloadStage.Installed or DownloadStage.UpdateAvailable => null,
        _ => Detail?.Profile switch
        {
            null => null,
            { Release.Files.Count: 0 } => Strings.ModDetail_ThisModHasNoFiles,
            _ when OnlyRar => Strings.ModDetail_OnlyRarFiles,
            _ when !settings.Allows(DataFlow.GameBananaDownloads) =>
                Strings.ModDetail_YouDidNotAllowDownloads,
            { Freshness.IsFallback: true } => Strings.ModDetail_SavedPageDownloadNeedsGameBanana,
            _ => Localized.Format(Strings.ModDetail_WithoutIsolationFrogLockDoesNot, (isolation?.ImportBlockedReason ?? "")),
        },
    };

    public string? InstallStatus => Result is not null ? null : Stage switch
    {
        DownloadStage.Installed when Installed(state.Snapshot) is { } entry => updates.For(entry.Id)?.State == UpdateState.Withdrawn
            ? Strings.ModDetail_ThisModWasWithdrawnBy
            : Localized.Format(Strings.ModDetail_InYourLibrarySinceWhether, Formats.Date(entry.ImportedAt)),
        DownloadStage.UpdateAvailable when Installed(state.Snapshot) is { } entry => entry.Staged is { } staged
            ? Localized.Format(Strings.Common_VersionIsAlreadyDownloadedAnd, staged.Version ?? Strings.Common_New)
            : Localized.Format(Strings.ModDetail_YouHaveVersionGameBananaOffers, entry.Release?.Version ?? Strings.Common_Unnumbered),
        _ => null,
    };

    public DownloadResult? Result
    {
        get
        {
            if (_requestFailure is { } refused)
            {
                return new(refused, StatusKind.Failed);
            }

            var snapshot = state.Snapshot;
            var installed = Installed(snapshot);
            if (installed is not null && snapshot.ReviewRequired.Any(pending => pending.Id == installed.Id))
            {
                return new(snapshot.Facts.GetValueOrDefault(installed.Id)?.Chosen is not null ? Strings.ModDetail_ActiveNeedsReview : Strings.ModDetail_DownloadedNeedsReview,
                    StatusKind.ReviewRequired);
            }

            if (installed is not null && installed.ImportedAt >= _visitedAt)
            {
                return snapshot.Facts.TryGetValue(installed.Id, out var facts) && facts.Chosen is not null && snapshot.Chosen is { } profile
                    ? new(Localized.Format(Strings.ModDetail_DownloadedAndActive, profile.Name), StatusKind.Prepared)
                    : new(Strings.ModDetail_DownloadedNotActive, StatusKind.Prepared);
            }

            if (ShownDownload(snapshot) is not null)
            {
                return null;
            }

            if (installed is null && IsPaused(snapshot))
            {
                return new(Strings.Downloads_PausedDetail, StatusKind.Pending);
            }

            var failed = snapshot.FailedOperations
                .Where(operation => operation.State == OperationState.Failed && (installed is null || operation.CreatedAt >= _visitedAt)
                    && snapshot.DownloadOf(operation)?.Source.Item == item)
                .MaxBy(operation => operation.CreatedAt);
            return failed is not null
                ? new(failed.Failure is { } failure ? FailureTexts.Of(failure)
                    : Localized.Format(Strings.ModDetail_CouldNotInstallYourLibrary, Detail?.Profile.Item.Name ?? Strings.ModDetail_TheMod),
                    StatusKind.Failed)
                : null;
        }
    }

    public bool HasResult => Result is not null;

    public string? Notice => Detail?.Profile.Freshness is { Fallback: { } fallback, SavedAt: var savedAt }
        ? Localized.Format(Strings.ModDetail_ShowingTheModPageSaved, (fallback.Kind == CatalogFailureKind.Offline ? Strings.ModDetail_NoConnectionToGameBanana : FailureTexts.Catalog(fallback)), Formats.Date(savedAt), Formats.Time(savedAt))
        : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Extras { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        state.PropertyChanged += OnStateChanged;
        if (isolation is not null)
        {
            isolation.PropertyChanged += OnStateChanged;
        }

        if (queue is not null)
        {
            queue.ProgressChanged += OnProgress;
        }

        if (Detail is null)
        {
            Loading = LoadAsync(loads);
        }
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        if (isolation is not null)
        {
            isolation.PropertyChanged -= OnStateChanged;
        }

        if (queue is not null)
        {
            queue.ProgressChanged -= OnProgress;
        }
    }

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() =>
        {
            var snapshot = state.Snapshot;
            if (snapshot.Unfinished.FirstOrDefault(known => known.Id == operation) is not { } download
                || snapshot.DownloadOf(download)?.Source.Item != item)
            {
                return;
            }

            _progress[operation] = progress;
            _rate.Sample(operation, progress);
            RefreshProgress();
        });

    private void RefreshProgress()
    {
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(ProgressFigures));
        OnPropertyChanged(nameof(ProgressNote));
    }

    [RelayCommand(CanExecute = nameof(CanDownload), AllowConcurrentExecutions = false)]
    private async Task DownloadAsync()
    {
        switch (Stage)
        {
            case DownloadStage.Installed:
                ShowInLibrary();
                return;
            case DownloadStage.UpdateAvailable when Installed(state.Snapshot) is { } entry:
                overlays.Open(new UpdateReviewRoute(entry.Id));
                return;
            case DownloadStage.Ready when Detail is { Profile.Release.Files.Count: > 1 }:
                overlays.Open(new FilePickerRoute(item, null));
                return;
            case DownloadStage.Ready when Detail is { } shown:
                try
                {
                    await install.ExecuteAsync(shown.Profile.Release, shown.Profile.Item.Name, [shown.Profile.Release.Files[0]], _loads);
                    _requestFailure = null;
                }
                catch (InvalidOperationException exception)
                {
                    _requestFailure = FailureTexts.Of(exception);
                }

                state.Refresh();
                Refresh();
                return;
        }
    }


    [RelayCommand(CanExecute = nameof(CanOpenPage))]
    private async Task OpenPageAsync()
    {
        if (Page is not { } page)
        {
            return;
        }

        var opened = OpenPage is { } open && await open(page);
        _pageFailure = opened ? null : Strings.ModDetail_TheBrowserDidNotOpen;
        OnPropertyChanged(nameof(PageReason));
        OnPropertyChanged(nameof(ShowsAddress));
    }

    [RelayCommand]
    private void OpenRequirement(RequirementRow? requirement)
    {
        if (requirement?.Item is { } required)
        {
            navigator.NavigateTo(new ModDetailRoute(required));
        }
    }

    private void ShowInLibrary()
    {
        var entry = Installed(state.Snapshot);
        navigator.NavigateTo(new LibraryRoute());
        if (entry is not null)
        {
            (navigator.Current as LibraryViewModel)?.Reveal(entry.Id);
        }
    }

    private LibraryEntry? Installed(AppSnapshot snapshot) => snapshot.Entries.FirstOrDefault(entry => entry.Release?.Item == item);

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Snapshot) or nameof(IsolationState.Status) or nameof(IsolationState.IsChecking))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var snapshot = state.Snapshot;
        foreach (var gone in _progress.Keys.Where(id => snapshot.Unfinished.All(operation => operation.Id != id)).ToList())
        {
            _progress.Remove(gone);
        }

        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(DownloadText));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(DownloadReason));
        OnPropertyChanged(nameof(InstallStatus));
        OnPropertyChanged(nameof(Result));
        OnPropertyChanged(nameof(HasResult));
        RefreshProgress();
        DownloadCommand.NotifyCanExecuteChanged();
        CancelDownloadCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Back()
    {
        if (!navigator.GoBack())
        {
            navigator.NavigateTo(new ExploreRoute());
        }
    }

    [RelayCommand]
    private void Retry() => Loading = LoadAsync(_loads);

    private void ShowGallery(ModProfile profile)
    {
        var shown = profile.Item;
        var policy = settings.Get(SettingsRegistry.AdultContent);
        var hidden = shown.Rating == ContentRating.Adult && policy == AdultContentPolicy.Hide;
        _blur = shown.Rating == ContentRating.Adult && policy == AdultContentPolicy.Blur;
        _images = thumbnails is not null && !hidden ? profile.Images : [];
        Gallery = [.. _images.Select((image, index) => new GalleryImage(index,
            new ThumbnailSource(thumbnails!, image.SmallImage, ThumbnailSpec.Card with { Blur = _blur }),
            Localized.Format(Strings.ModDetail_ImageNumber, index + 1, _images.Count)))];
        Hero = null;
        HeroPreview = null;
        SelectedImage = Gallery.Count > 0 ? Gallery[0] : null;
        DescriptionImages = new DescriptionImages(thumbnails, hidden, _blur);
        HeroPlaceholder = profile.Images.Count == 0 ? Strings.ModDetail_NoPreview
            : hidden ? Strings.ModDetail_ImageHiddenAdultContentAccording
            : thumbnails?.Blocked() is { } blocked ? FailureTexts.Of(blocked) : Strings.ModDetail_GameBananaPreview;
    }

    private void ShowImage(int index)
    {
        if (thumbnails is null || index < 0 || index >= _images.Count)
        {
            return;
        }

        var image = _images[index];
        Hero = new ThumbnailSource(thumbnails, image.Image, ThumbnailSpec.Hero with { Blur = _blur });
        HeroPreview = image.QuickImage != image.Image && image.QuickImage != image.SmallImage
            ? new ThumbnailSource(thumbnails, image.QuickImage, ThumbnailSpec.Card with { Blur = _blur })
            : null;
    }

    private async Task ShowTagAsync(ModProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            if (cardFacts is not null
                && (await cardFacts.ExecuteAsync(item.Section, [item.Id], cancellationToken)).TryGetValue(item.Id, out var facts))
            {
                var shown = profile.Item with { Root = facts.Root ?? profile.Item.Root, Category = facts.Category ?? profile.Item.Category };
                Tag = CatalogTag.Of(shown, [], facts.Parent ?? profile.Parent, facts.Category ?? profile.Item.Category);
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (CatalogUnavailableException)
        {
        }

        _tagUnknown = true;
        OnPropertyChanged(nameof(TagText));
        OnPropertyChanged(nameof(HasCategory));
    }

    private async Task ShowUpdatesAsync(ModProfile profile, CancellationToken cancellationToken)
    {
        if (modUpdates is null)
        {
            return;
        }

        try
        {
            var found = await modUpdates.ExecuteAsync(profile, cancellationToken);
            Updates = [.. found.Select(update => new UpdateRow(
                update.Version,
                update.Added is { } added ? Formats.LongDate(added) : Strings.ModDetail_NotAvailable,
                update.Title,
                [.. update.Changes.Select(Change)]))];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (CatalogUnavailableException)
        {
        }
    }

    private static ChangeRow Change(ModChange change) => change.Category.ToUpperInvariant() switch
    {
        "ADDITION" or "FEATURE" => new(Strings.ModDetail_ChangeAdded, change.Text, ChangeTone.Added),
        "IMPROVEMENT" or "ADJUSTMENT" or "OPTIMIZATION" or "TWEAK" or "OVERHAUL" or "REFACTOR" or "AMENDMENT"
            => new(Strings.ModDetail_ChangeImproved, change.Text, ChangeTone.Improved),
        "BUGFIX" => new(Strings.ModDetail_ChangeFixed, change.Text, ChangeTone.Fixed),
        "REMOVAL" => new(Strings.ModDetail_ChangeRemoved, change.Text, ChangeTone.Removed),
        _ => new(change.Category, change.Text),
    };

    private List<AuthorRow> AuthorsOf(ModProfile profile)
    {
        var rows = new List<AuthorRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if ((profile.Submitter?.Name ?? profile.Item.Author) is { Length: > 0 } submitter && seen.Add(submitter))
        {
            var avatar = profile.Submitter?.Avatar is { } picture && thumbnails is not null
                ? new ThumbnailSource(thumbnails, picture, ThumbnailSpec.Icon)
                : null;
            rows.Add(new AuthorRow(submitter, Strings.ModDetail_Author, avatar));
        }

        foreach (var group in profile.Credits)
        {
            foreach (var person in group.Credits)
            {
                if (person.Name.Length > 0 && seen.Add(person.Name))
                {
                    rows.Add(new AuthorRow(person.Name, person.Role is { Length: > 0 } role ? role : group.Name, null));
                }
            }
        }

        return rows;
    }

    private static string Metric(long? value) => value is { } count ? Formats.Count(count) : Strings.Common_NotAvailable;

    private static string UpdatesText(ModProfile profile) => profile.UpdatesCount switch
    {
        0 => Strings.ModDetail_TheAuthorHasPublishedUpdates,
        1 => Strings.ModDetail_TheAuthorHasPublished1,
        var count => Localized.Format(Strings.ModDetail_TheAuthorHasPublishedUpdates2, count),
    };

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Phase = ModDetailPhase.Loading;
        try
        {
            Detail = await detail.ExecuteAsync(item, cancellationToken);
            ShowGallery(Detail.Profile);
            Failure = null;
            Phase = ModDetailPhase.Ready;
            Extras = Task.WhenAll(ShowTagAsync(Detail.Profile, cancellationToken), ShowUpdatesAsync(Detail.Profile, cancellationToken));
            if (Installed(state.Snapshot) is { Release: not null } entry)
            {
                updates.Record(CheckForUpdates.Compare(entry, Detail.Profile, DateTimeOffset.UtcNow));
            }

            Refresh();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (CatalogUnavailableException exception)
        {
            Failure = exception.Failure;
            Phase = ModDetailPhase.Failed;
        }
    }
}
