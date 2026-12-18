using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Profiles;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CollectionViewModel(ProviderItemId collection, ReadCollectionItems read, GetCategories categories, GetCardFacts facts,
    CollectionInstalls installs, IProfileStore profiles, CurrentSettings settings, AppState state, InstallationState installations,
    INavigator navigator, Overlays overlays, RequestThumbnail? thumbnails = null) : ScreenViewModel
{
    private IReadOnlyList<CatalogItem> _wanted = [];
    private CatalogItem? _item;
    private bool _startWhenRead;
    private AdultContentPolicy _policy;

    public ObservableCollection<CatalogCard> Cards { get; } = [];

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string ByLine { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool IsReading { get; private set; } = true;

    [ObservableProperty]
    public partial string? ReadingText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string ActionText { get; private set; } = Strings.Collection_Download;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool HasPending { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial string? ProgressText { get; private set; }

    [ObservableProperty]
    public partial string Explanation { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    public bool IsEmpty => !IsReading && Failure is null && _wanted.Count == 0;

    public string? BlockedReason => installations.IsLoaded && installations.Selected is null ? Strings.Library_WithoutAnInstallationTheLibrary : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Starting { get; private set; } = Task.CompletedTask;

    private int Unsupported { get; set; }

    private int HiddenAdult { get; set; }

    public void Introduce(CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _item = item;
        Name = item.Name;
        ByLine = item.Author is { } author ? Localized.Format(Strings.Common_ByAuthor, author) : Strings.Common_AuthorNotAvailable;
        ShowProgress();
    }

    public void StartWhenRead()
    {
        _startWhenRead = true;
        StartIfAsked();
    }

    protected override void OnActivated(CancellationToken loads)
    {
        state.PropertyChanged += OnStateChanged;
        installations.PropertyChanged += OnInstallationChanged;
        installs.Changed += OnInstallsChanged;
        if (Failure is not null || settings.Get(SettingsRegistry.AdultContent) != _policy || IsReading)
        {
            Loading = LoadAsync(loads);
        }

        ShowProgress();
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        installations.PropertyChanged -= OnInstallationChanged;
        installs.Changed -= OnInstallsChanged;
        _startWhenRead = false;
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
    private void Retry() => Loading = LoadAsync(CancellationToken.None);

    [RelayCommand]
    private void Open(CatalogCard card) => navigator.NavigateTo(new ModDetailRoute(card.Item.Id));

    [RelayCommand]
    private void DownloadOne(CatalogCard card) => overlays.Open(new FilePickerRoute(card.Item.Id, null));

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private Task DownloadAsync() => Starting = StartAsync();

    private bool CanDownload() => !IsReading && HasPending && ProgressText is null && installations.Selected is not null;

    private async Task StartAsync()
    {
        if (_item is not { } item)
        {
            return;
        }

        Failure = await installs.ExecuteAsync(item, Pending(), CancellationToken.None);
        ShowProgress();
    }

    private void StartIfAsked()
    {
        if (_startWhenRead && DownloadCommand.CanExecute(null))
        {
            _startWhenRead = false;
            DownloadCommand.Execute(null);
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsReading = true;
        Failure = null;
        _policy = settings.Get(SettingsRegistry.AdultContent);
        try
        {
            var tree = (await categories.ExecuteAsync(CatalogSection.Mod, cancellationToken)).Tree;
            var progress = new Progress<CollectionContent>(content => Show(content, tree));
            var content = await read.ExecuteAsync(collection, ((IProgress<CollectionContent>)progress).Report, cancellationToken);
            Show(content, tree);
            IsReading = false;
            ReadingText = null;
            ShowProgress();
            StartIfAsked();
            await ShowFactsAsync(tree, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (CatalogUnavailableException exception)
        {
            IsReading = false;
            Failure = FailureTexts.Catalog(exception.Failure);
        }
    }

    private void Show(CollectionContent content, IReadOnlyList<CatalogCategory> tree)
    {
        if (!content.IsComplete && (!IsReading || content.Items.Count < _wanted.Count + HiddenAdult))
        {
            return;
        }

        _wanted = _policy == AdultContentPolicy.Hide ? [.. content.Items.Where(item => item.Rating != ContentRating.Adult)] : content.Items;
        HiddenAdult = content.Items.Count - _wanted.Count;
        Unsupported = content.Unsupported;
        ReadingText = content.IsComplete ? null
            : Localized.Format(Strings.Collection_Reading, Formats.Count(content.Items.Count + content.Unsupported), Formats.Count(content.TotalCount));
        for (var index = Cards.Count; index < _wanted.Count; index++)
        {
            var item = _wanted[index];
            Cards.Add(new CatalogCard(item, index, _policy == AdultContentPolicy.Blur && item.Rating == ContentRating.Adult, thumbnails, tree: tree));
        }

        while (Cards.Count > _wanted.Count)
        {
            Cards.RemoveAt(Cards.Count - 1);
        }

        OnPropertyChanged(nameof(IsEmpty));
        MarkHeld();
    }

    private async Task ShowFactsAsync(IReadOnlyList<CatalogCategory> tree, CancellationToken cancellationToken)
    {
        foreach (var section in Cards.Where(card => !card.IsConcealed).GroupBy(card => card.Item.Id.Section).ToList())
        {
            try
            {
                var found = await facts.ExecuteAsync(section.Key, [.. section.Select(card => card.Item.Id.Id)], cancellationToken);
                foreach (var card in section)
                {
                    if (found.TryGetValue(card.Item.Id.Id, out var known))
                    {
                        card.Apply(known, section.Key == CatalogSection.Mod ? tree : []);
                    }
                }
            }
            catch (CatalogUnavailableException)
            {
            }
        }
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            MarkHeld();
            ShowProgress();
        }
    }

    private void OnInstallationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(BlockedReason));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private void OnInstallsChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(ShowProgress);

    private void MarkHeld()
    {
        var held = state.Snapshot.Entries.Select(entry => entry.Release?.Item).OfType<ProviderItemId>().ToHashSet();
        foreach (var card in Cards)
        {
            card.IsInLibrary = held.Contains(card.Item.Id);
        }
    }

    private List<CatalogItem> Pending()
    {
        var active = Active();
        var holds = installs.HoldsOf(collection);
        return [.. _wanted.Where(item => !active.Contains(item.Id) && holds.GetValueOrDefault(item.Id, CollectionHold.Failed) != CollectionHold.NothingToInstall)];
    }

    private HashSet<ProviderItemId> Active()
    {
        if (profiles.OfCollection(collection) is not { } profile)
        {
            return [];
        }

        var chosen = profiles.Draft(profile.Id).Entries.ToHashSet();
        return [.. state.Snapshot.Entries.Where(entry => chosen.Contains(entry.Id)).Select(entry => entry.Release?.Item).OfType<ProviderItemId>()];
    }

    private void ShowProgress()
    {
        var profile = profiles.OfCollection(collection);
        var active = Active();
        var done = _wanted.Count(item => active.Contains(item.Id));
        var holds = installs.HoldsOf(collection);
        var moving = installs.IsStarting(collection) || (profile is not null && profiles.AwaitedBy(profile.Id).Any(installs.IsMoving));
        var pending = Pending().Count;
        HasPending = pending > 0;
        ProgressText = moving ? Localized.Format(Strings.Collection_Downloading, Math.Min(done + 1, Math.Max(_wanted.Count, 1)), _wanted.Count) : null;
        ActionText = profile is null ? Strings.Collection_Download
            : pending == 0 ? Strings.Collection_Ready
            : Localized.Format(Strings.Collection_DownloadRest, pending);
        Explanation = profile is null
            ? Localized.Format(Strings.Collection_Explains, Name)
            : Localized.Format(Strings.Collection_ActiveIn, done, _wanted.Count, profile.Name);

        var notes = new List<string>();
        void Note(int count, string one, string many)
        {
            if (count > 0)
            {
                notes.Add(count == 1 ? one : Localized.Format(many, count));
            }
        }

        var waiting = state.Snapshot.Entries.Count(entry => profile is not null && entry.Release?.Item is { } item && !active.Contains(item)
            && _wanted.Any(wanted => wanted.Id == item) && !installs.IsMoving(item));
        Note(holds.Values.Count(hold => hold == CollectionHold.NeedsChoice), Strings.Collection_NeedsChoiceOne, Strings.Collection_NeedsChoice);
        Note(waiting, Strings.Collection_NeedsReviewOne, Strings.Collection_NeedsReview);
        Note(holds.Values.Count(hold => hold == CollectionHold.Failed), Strings.Collection_FailedOne, Strings.Collection_Failed);
        Note(holds.Values.Count(hold => hold == CollectionHold.NothingToInstall), Strings.Collection_NothingToInstallOne, Strings.Collection_NothingToInstall);
        Note(Unsupported, Strings.Collection_UnsupportedOne, Strings.Collection_Unsupported);
        Note(HiddenAdult, Strings.Collection_HiddenNsfwOne, Strings.Collection_HiddenNsfw);
        Notes = notes;
        DownloadCommand.NotifyCanExecuteChanged();
    }
}
