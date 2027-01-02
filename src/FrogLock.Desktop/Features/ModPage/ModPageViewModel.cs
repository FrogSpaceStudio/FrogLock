using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModPage;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "El token de la lectura no tiene temporizador: cancelado no retiene nada.")]
public sealed partial class ModPageViewModel(
    GetModDetail detail,
    CatalogAccess access,
    CurrentSettings settings,
    AppState state,
    UpdateChecks updates,
    ILogger<ModPageViewModel> logger,
    RequestThumbnail? thumbnails = null,
    GetCardFacts? cardFacts = null,
    GetModUpdates? modUpdates = null,
    ModVideos? videos = null,
    Overlays? overlays = null) : ObservableObject
{
    private ModPageSeed? _seed;
    private string? _pageFailure;

    private CancellationTokenSource? _reading;

    private bool _extrasRead;

    private IReadOnlyList<CatalogImage> _images = [];
    private bool _blur;

    private AdultContentPolicy _adultContent;

    public ProviderItemId? Item => _seed?.Item;

    public event Action<ModProfile>? PageRead;

    public ModFilesViewModel? Files { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage), nameof(IsLoading), nameof(IsReady), nameof(IsFailed))]
    public partial ModPagePhase Phase { get; private set; }

    [ObservableProperty]
    public partial string? FailureText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(HasLicense), nameof(HasFiles), nameof(Hashes), nameof(HasHashes),
        nameof(SavedNotice), nameof(IsTruncated), nameof(HasCategory), nameof(IsAdult), nameof(Submitter), nameof(HasSubmitter), nameof(People),
        nameof(CollaboratorsText), nameof(HasCollaborators), nameof(TagText), nameof(IsHeroTag))]
    public partial Core.Catalog.ModDetail? Detail { get; private set; }

    private IReadOnlyList<AuthorRow> _authors = [];

    partial void OnDetailChanging(Core.Catalog.ModDetail? value)
    {
        _authors = value is null ? [] : AuthorsOf(value.Profile);
        TabOf(ContentTabKind.Credits)?.Count = value is null ? null : Formats.Count(_authors.Count);
    }

    partial void OnTagChanged(CatalogTag? value) => ShowHeroIcon();

    private void ShowHeroIcon()
    {
        if ((Tag?.HeroIcon ?? _seed?.HeroIcon) is not { } icon || thumbnails is null)
        {
            HeroIcon = null;
        }
        else if (HeroIcon?.Image != icon)
        {
            HeroIcon = new ThumbnailSource(thumbnails, icon, ThumbnailSpec.Icon);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagText), nameof(IsHeroTag), nameof(HasCategory))]
    public partial CatalogTag? Tag { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LatestUpdate), nameof(HasLatestUpdate), nameof(LatestUpdateLabel), nameof(UpdatesShownText))]
    public partial IReadOnlyList<UpdateRow> Updates { get; private set; } = [];

    partial void OnUpdatesChanged(IReadOnlyList<UpdateRow> value)
    {
        if (TabOf(ContentTabKind.Changelog) is not { } changelog)
        {
            if (value.Count > 0)
            {
                Tabs.Insert(Tabs.IndexOf(TabOf(ContentTabKind.License)!), new(ContentTabKind.Changelog, Strings.ModDetail_Changelog));
            }
        }
        else if (value.Count == 0)
        {
            if (SelectedTab == changelog)
            {
                SelectedTab = Tabs[0];
            }

            Tabs.Remove(changelog);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGallery), nameof(ShowsArrows))]
    public partial IReadOnlyList<GalleryImage> Gallery { get; private set; } = [];

    public bool HasGallery => Gallery.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImageCounter), nameof(GalleryName), nameof(ShowsVideo), nameof(OffersVideo), nameof(VideoAddress))]
    [NotifyCanExecuteChangedFor(nameof(PreviousImageCommand), nameof(NextImageCommand))]
    public partial GalleryImage? SelectedImage { get; set; }

    partial void OnSelectedImageChanged(GalleryImage? value)
    {
        CloseVideo();
        CheckVideo();
        if (value is not null)
        {
            ShowImage(value.Index);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersVideo), nameof(ShowsArrows))]
    public partial YouTubeVideo? PlayingVideo { get; private set; }

    [ObservableProperty]
    public partial bool IsVideoOpening { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersVideo))]
    public partial string? VideoReason { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VideoAddress))]
    private partial bool VideoLinkFailed { get; set; }

    public bool ShowsVideo => SelectedImage is { Video: not null };

    public bool OffersVideo => ShowsVideo && PlayingVideo is null && VideoReason is null;

    public bool OffersYouTube => VideoPlayer is not null;

    public string? VideoAddress => VideoLinkFailed ? SelectedImage?.Video?.Page.AbsoluteUri : null;

    public bool ShowsArrows => HasGallery && PlayingVideo is null;

    public IVideoPlayer? VideoPlayer => videos?.Player;

    public Func<Uri, Task<bool>>? OpenVideoPage { get; set; }

    [RelayCommand]
    private void PlayVideo()
    {
        CheckVideo();
        if (OffersVideo)
        {
            IsVideoOpening = true;
            PlayingVideo = SelectedImage!.Video;
        }
    }

    [RelayCommand]
    private async Task WatchOnYouTubeAsync()
    {
        if (SelectedImage is not { Video: { } video } shown)
        {
            return;
        }

        var opened = OpenVideoPage is { } open && await open(video.Page);
        if (!opened && SelectedImage == shown)
        {
            VideoLinkFailed = true;
            VideoReason = Strings.ModDetail_TheBrowserDidNotOpen;
        }
    }

    public void CloseVideo()
    {
        PlayingVideo = null;
        IsVideoOpening = false;
    }

    internal void OnPlayback(VideoPlayback playback)
    {
        if (playback == VideoPlayback.Opened)
        {
            IsVideoOpening = false;
            return;
        }

        CloseVideo();
        if (playback == VideoPlayback.Failed)
        {
            VideoReason = Strings.ModDetail_VideoFailed;
        }
    }

    private void CheckVideo()
    {
        VideoLinkFailed = false;
        VideoReason = !ShowsVideo || videos is null ? null
            : videos.Blocked() is { } blocked ? FailureTexts.Of(blocked)
            : videos.Player is not { } player ? Strings.ModDetail_VideoIsSample
            : player.IsAvailable ? null
            : Strings.ModDetail_VideoNeedsWebView;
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

    [RelayCommand]
    private void OpenImage() => overlays?.Open(new ImageViewerViewModel(this, overlays));

    [ObservableProperty]
    public partial ThumbnailSource? Hero { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? HeroPreview { get; private set; }

    [ObservableProperty]
    public partial string? HeroPlaceholder { get; private set; }

    public string Initials => _seed?.Initials ?? "";

    public bool IsSound => _seed is { IsSound: true };

    public bool KeepsPageRoom => _seed is { Item: not null } and ({ Cover: not null } or { Name: not null });

    public bool HasPage => Phase != ModPagePhase.None;

    public bool IsLoading => Phase == ModPagePhase.Loading;

    public bool IsReady => Phase == ModPagePhase.Ready;

    public bool IsFailed => Phase == ModPagePhase.Failed;

    public bool IsSample => access.IsSample;

    public string Title => _seed?.Name ?? Detail?.Profile.Item.Name ?? Strings.ModDetail_ModPage;

    public string? TagText => Tag is { } tag ? tag.Hero ?? Explore.CatalogCard.KindText(tag.Kind)
        : _seed?.Tag ?? (_tagUnknown ? Detail?.Profile.Item.Category?.Name : null);

    private bool _tagUnknown;

    public bool HasCategory => TagText is not null;

    public bool IsHeroTag => Tag is { } tag ? tag.Hero is not null : _seed?.HeroIcon is not null;

    [ObservableProperty]
    public partial ThumbnailSource? HeroIcon { get; private set; }

    public AuthorRow? Submitter => _authors.Count > 0 ? _authors[0]
        : _seed?.Author is { Length: > 0 } author ? new AuthorRow(author, Strings.ModDetail_Author, null) : null;

    public bool HasSubmitter => Submitter is not null;

    public IReadOnlyList<AuthorRow> People => _authors;

    public bool HasCollaborators => _authors.Count > 1;

    public string? CollaboratorsText => (_authors.Count - 1) switch
    {
        <= 0 => null,
        1 => Strings.ModDetail_OneCollaborator,
        var rest => Localized.Format(Strings.ModDetail_Collaborators, rest),
    };

    public ObservableCollection<ContentTab> Tabs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDescription), nameof(ShowsFiles), nameof(ShowsCredits), nameof(ShowsChangelog), nameof(ShowsLicense))]
    public partial ContentTab? SelectedTab { get; set; }

    public bool ShowsDescription => SelectedTab is null or { Kind: ContentTabKind.Description };

    public bool ShowsFiles => SelectedTab is { Kind: ContentTabKind.Files };

    public bool ShowsCredits => SelectedTab is { Kind: ContentTabKind.Credits };

    public bool ShowsChangelog => SelectedTab is { Kind: ContentTabKind.Changelog };

    public bool ShowsLicense => SelectedTab is { Kind: ContentTabKind.License };

    public void Select(ContentTabKind kind) => SelectedTab = TabOf(kind) ?? SelectedTab;

    [RelayCommand]
    private void ShowCredits() => Select(ContentTabKind.Credits);

    [RelayCommand]
    private void ShowChangelog() => Select(ContentTabKind.Changelog);

    private ContentTab? TabOf(ContentTabKind kind) => Tabs.FirstOrDefault(tab => tab.Kind == kind);

    [ObservableProperty]
    public partial DescriptionImages? DescriptionImages { get; private set; }

    public UpdateRow? LatestUpdate => Updates.Count > 0 ? Updates[0] : null;

    public bool HasLatestUpdate => LatestUpdate is not null;

    public string? LatestUpdateLabel => LatestUpdate is { } latest
        ? latest.Version is { } version ? Localized.Format(Strings.ModDetail_LatestUpdate, version) : Strings.ModDetail_LatestUpdateUnnumbered
        : null;

    public string? UpdatesShownText => Detail?.Profile.UpdatesCount is { } total && total > Updates.Count && Updates.Count > 0
        ? Localized.Format(Strings.ModDetail_UpdatesShown, Updates.Count, total)
        : null;

    public bool IsAdult => Detail?.Profile.Item.Rating == ContentRating.Adult;

    public bool HasLicense => Detail is { License.IsEmpty: false };

    public bool HasFiles => Detail is { Profile.Release.Files.Count: > 0 } || Files is { Tiles.Count: > 0 };

    public IReadOnlyList<HashRow> Hashes => [.. (Detail?.Profile.Release.Files ?? [])
        .Where(file => file.Md5Hint is not null)
        .OrderByDescending(file => file.Added)
        .Select(file => new HashRow(file.Name, Localized.Format(Strings.ModDetail_MD5AccordingToGameBanana, file.Md5Hint!)))];

    public bool HasHashes => Hashes.Count > 0;

    public bool IsTruncated => Detail is { Description.IsTruncated: true };

    public ProviderPage? Page => Item is { } item ? access.PageOf(item) : null;

    public string? PageAddress => Page?.Address.AbsoluteUri;

    public bool ShowsAddress => _pageFailure is not null && PageAddress is not null;

    public bool CanOpenPage => Page is not null;

    public string? PageReason => Item is null ? null : Page is null ? Strings.ModDetail_SampleDataHasNoGameBananaPage : _pageFailure;

    public Func<ProviderPage, Task<bool>>? OpenPage { get; set; }

    public string? SavedNotice => Detail?.Profile.Freshness is { Fallback: { } fallback, SavedAt: var savedAt }
        ? Localized.Format(Strings.ModDetail_ShowingTheModPageSaved, (fallback.Kind == CatalogFailureKind.Offline ? Strings.ModDetail_NoConnectionToGameBanana : FailureTexts.Catalog(fallback)), Formats.Date(savedAt), Formats.Time(savedAt))
        : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Extras { get; private set; } = Task.CompletedTask;

    public void Show(ModPageSeed? seed)
    {
        var same = seed?.Item is { } item && item == Item;
        _seed = seed;
        if (!same)
        {
            _reading?.Cancel();
            Clear();
        }

        ShowSeed();
        Files?.PropertyChanged -= OnFilesChanged;
        if (Item is null)
        {
            return;
        }

        Files?.PropertyChanged += OnFilesChanged;
        if (IsReady && IsAdult && settings.Get(SettingsRegistry.AdultContent) != _adultContent)
        {
            ShowGallery(Detail!.Profile);
        }
        else if (PlayingVideo is null)
        {
            CheckVideo();
        }

        if (Phase != ModPagePhase.Ready)
        {
            if (_reading is not { IsCancellationRequested: false })
            {
                Read();
            }
        }
        else if (!_extrasRead && _reading is { IsCancellationRequested: true })
        {
            _reading = new CancellationTokenSource();
            Extras = ReadExtrasAsync(Detail!.Profile, _reading.Token);
        }
    }

    public void Stop()
    {
        _reading?.Cancel();
        CloseVideo();
        Files?.PropertyChanged -= OnFilesChanged;
    }

    private void Clear()
    {
        SelectedTab = Tabs.FirstOrDefault();
        Phase = ModPagePhase.None;
        FailureText = null;
        Updates = [];
        Detail = null;
        _tagUnknown = false;
        Tag = null;
        _images = [];
        Gallery = [];
        SelectedImage = null;
        HeroPreview = null;
        HeroPlaceholder = null;
        DescriptionImages = null;
        _pageFailure = null;
        TabOf(ContentTabKind.Files)?.Count = null;
        if (Item is null)
        {
            Tabs.Clear();
            SelectedTab = null;
        }
        else if (Tabs.Count == 0)
        {
            Tabs.Add(new(ContentTabKind.Description, Strings.ModDetail_Description));
            if (Files is not null)
            {
                Tabs.Add(new(ContentTabKind.Files, Strings.Common_Files3));
            }

            Tabs.Add(new(ContentTabKind.Credits, Strings.ModDetail_Credits));
            Tabs.Add(new(ContentTabKind.License, Strings.ModDetail_License));
            SelectedTab = Tabs[0];
        }
    }

    private void ShowSeed()
    {
        ShowHeroIcon();
        if (Gallery.Count == 0)
        {
            Hero = _seed?.Cover;
        }

        OnPropertyChanged(nameof(Item));
        OnPropertyChanged(nameof(KeepsPageRoom));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Submitter));
        OnPropertyChanged(nameof(HasSubmitter));
        OnPropertyChanged(nameof(TagText));
        OnPropertyChanged(nameof(HasCategory));
        OnPropertyChanged(nameof(IsHeroTag));
        OnPropertyChanged(nameof(Initials));
        OnPropertyChanged(nameof(IsSound));
        OnPropertyChanged(nameof(Page));
        OnPropertyChanged(nameof(PageAddress));
        OnPropertyChanged(nameof(CanOpenPage));
        OnPropertyChanged(nameof(PageReason));
        OnPropertyChanged(nameof(ShowsAddress));
        OpenPageCommand.NotifyCanExecuteChanged();
    }

    private void OnFilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModFilesViewModel.Count) && Files is { Count.Length: > 0 })
        {
            TabOf(ContentTabKind.Files)?.Count = Formats.Count(Files.Tiles.Count);
            OnPropertyChanged(nameof(HasFiles));
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenPage))]
    private async Task OpenPageAsync()
    {
        if (Page is not { } page)
        {
            return;
        }

        var item = Item;
        var opened = OpenPage is { } open && await open(page);
        if (Item != item)
        {
            return;
        }

        _pageFailure = opened ? null : Strings.ModDetail_TheBrowserDidNotOpen;
        OnPropertyChanged(nameof(PageReason));
        OnPropertyChanged(nameof(ShowsAddress));
    }

    [RelayCommand]
    private void Retry()
    {
        if (Item is not null)
        {
            Read();
        }
    }

    private void Read()
    {
        _reading?.Cancel();
        _reading = new CancellationTokenSource();
        Loading = LoadAsync(Item!, _reading.Token);
    }

    private void ShowGallery(ModProfile profile)
    {
        var shown = profile.Item;
        _adultContent = settings.Get(SettingsRegistry.AdultContent);
        var hidden = shown.Rating == ContentRating.Adult && _adultContent == AdultContentPolicy.Hide;
        _blur = shown.Rating == ContentRating.Adult && _adultContent == AdultContentPolicy.Blur;
        _images = thumbnails is not null && !hidden ? profile.Images : [];
        IReadOnlyList<YouTubeVideo> shownVideos = videos is not null && !hidden ? profile.Videos : [];
        var total = _images.Count + shownVideos.Count;
        Gallery =
        [
            .. _images.Select((image, index) => new GalleryImage(index,
                new ThumbnailSource(thumbnails!, image.SmallImage, ThumbnailSpec.Card with { Blur = _blur }),
                Localized.Format(Strings.ModDetail_ImageNumber, index + 1, total))),
            .. shownVideos.Select((video, index) => new GalleryImage(_images.Count + index, videos!.Cover(video, _blur),
                Localized.Format(Strings.ModDetail_VideoNumber, _images.Count + index + 1, total), video)),
        ];
        Hero = Gallery.Count == 0 ? _seed?.Cover : null;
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
            Hero = null;
            HeroPreview = null;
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
        var item = profile.Item.Id;
        try
        {
            if (cardFacts is not null
                && (await cardFacts.ExecuteAsync(item.Section, [item.Id], cancellationToken)).TryGetValue(item.Id, out var facts)
                && !cancellationToken.IsCancellationRequested)
            {
                var shown = profile.Item with { Root = facts.Root ?? profile.Item.Root, Category = facts.Category ?? profile.Item.Category };
                Tag = CatalogTag.Of(shown, [], facts.Parent ?? profile.Parent, facts.Category ?? profile.Item.Category);
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (CatalogUnavailableException)
        {
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                TagFailedLog(logger, exception, item);
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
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
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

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
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                ChangelogFailedLog(logger, exception, profile.Item.Id);
            }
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

    private async Task LoadAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        Phase = ModPagePhase.Loading;
        ModProfile page;
        try
        {
            var read = await detail.ExecuteAsync(item, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            page = read.Profile;
            Detail = read;
            ShowGallery(page);
            FailureText = null;
            Phase = ModPagePhase.Ready;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (exception is CatalogUnavailableException unavailable)
            {
                FailureText = FailureTexts.Catalog(unavailable.Failure);
            }
            else
            {
                ReadFailedLog(logger, exception, item);
                FailureText = Strings.ModPage_CouldNotRead;
            }

            Phase = ModPagePhase.Failed;
            return;
        }

        Extras = ReadExtrasAsync(page, cancellationToken);
        Tell(item, () =>
        {
            if (state.Snapshot.Entries.FirstOrDefault(entry => entry.Release?.Item == item) is { } installed)
            {
                updates.Record(CheckForUpdates.Compare(installed, page, DateTimeOffset.UtcNow));
            }
        });
        Tell(item, () => PageRead?.Invoke(page));
    }

    private void Tell(ProviderItemId item, Action what)
    {
        try
        {
            what();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            AfterReadFailedLog(logger, exception, item);
        }
    }

    private async Task ReadExtrasAsync(ModProfile profile, CancellationToken cancellationToken)
    {
        _extrasRead = false;
        await Task.WhenAll(ShowTagAsync(profile, cancellationToken), ShowUpdatesAsync(profile, cancellationToken));
        if (!cancellationToken.IsCancellationRequested)
        {
            _extrasRead = true;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer la página de {Item}")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception, ProviderItemId item);

    [LoggerMessage(Level = LogLevel.Error, Message = "La página de {Item} se leyó, pero falló quien esperaba leerla")]
    private static partial void AfterReadFailedLog(ILogger logger, Exception exception, ProviderItemId item);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer la etiqueta de {Item}")]
    private static partial void TagFailedLog(ILogger logger, Exception exception, ProviderItemId item);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer el registro de cambios de {Item}")]
    private static partial void ChangelogFailedLog(ILogger logger, Exception exception, ProviderItemId item);
}
