using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class SettingsViewModel : ScreenViewModel
{
    private const int SetupSteps = 5;

    private readonly InstallationState _installations;
    private readonly IsolationState? _isolation;
    private readonly CurrentSettings _settings;
    private readonly CatalogAccess _access;
    private readonly StorageReadings _storage;
    private readonly Overlays _overlays;
    private readonly ApplyWaiting _applyWaiting;

    private readonly StatusSettingItem _installation = SettingItems.Installation();
    private readonly StatusSettingItem _writes = SettingItems.Writes();
    private readonly StatusSettingItem _setup = new(SettingsSection.Game, Strings.Settings_InitialSetup,
        Strings.Settings_RepeatingItDoesNotDelete, Strings.Settings_OnboardingWizardFirstRunStart);
    private readonly StatusSettingItem _gameBanana = new(SettingsSection.Providers, "GameBanana",
        Strings.Settings_TheCatalogExploreSearchesAnd,
        Strings.Settings_ProviderCatalogPermissionAuthorizationExplore);
    private readonly ChoiceSettingItem[] _choices;
    private readonly CacheSetting[] _caches;
    private readonly StatusSettingItem _store = new(SettingsSection.Downloads, Strings.Settings_ModStore,
        Strings.Settings_YourModsBytesEachStored,
        Strings.Settings_SpaceDiskStoreCollectorUnused);
    private readonly ConsentSettingItem[] _consents;
    private readonly StatusSettingItem _telemetry = new(SettingsSection.Privacy, Strings.Settings_Telemetry,
        Strings.Settings_FrogLockDoesNotCollectOr,
        Strings.Settings_StatisticsUsageAnalyticsErrorsData);
    private readonly StatusSettingItem _isolationItem = SettingItems.Isolation();
    private readonly StatusSettingItem _version = new(SettingsSection.About, Strings.Settings_Version,
        Strings.Settings_FreeSoftwareUnderTheGNU, Strings.Settings_AboutVersionBuild);
    private readonly StatusSettingItem _dataFolder = new(SettingsSection.About, Strings.Settings_DataFolder,
        Strings.Settings_YourLibraryLibrarydbTheMod, Strings.Settings_PathDataFolderLibrarydbMove);

    private CancellationToken _loads;

    public SettingsViewModel(InstallationState installations, IsolationState? isolation, CurrentSettings settings, UpdateSetting update,
        RecordConsent consent, CatalogAccess access, StorageReadings storage, Overlays overlays, ApplyWaiting applyWaiting,
        AppUpdateState? appUpdate = null, ILoginStartup? loginStartup = null)
    {
        _installations = installations;
        _applyWaiting = applyWaiting;
        _isolation = isolation;
        _settings = settings;
        _access = access;
        _storage = storage;
        _overlays = overlays;
        _choices =
        [
            SettingItems.AdultContent(settings, update), SettingItems.Theme(settings, update), SettingItems.TextSize(settings, update),
            SettingItems.Language(settings, update), SettingItems.Contrast(settings, update), SettingItems.Motion(settings, update),
            SettingItems.KeepInBackground(settings, update),
            .. loginStartup is null ? Array.Empty<ChoiceSettingItem>() : [SettingItems.OpenWithWindows(loginStartup)],
        ];
        _consents = [.. DataFlowDisclosure.All.Select(disclosure => new ConsentSettingItem(disclosure, settings, consent))];
        _caches =
        [
            new(this, storage.Catalog, Strings.Settings_CatalogCache,
                Strings.Settings_SearchesAndModPagesSaved,
                Strings.Settings_CleanDeleteClearSpaceRegenerable, Strings.Settings_ClearCatalogCache, Strings.Settings_CatalogCacheCleared, Strings.Settings_Empty),
            new(this, storage.Thumbnails, Strings.Settings_ThumbnailCache,
                Strings.Settings_CatalogImagesAlreadyDecodedClearing,
                Strings.Settings_CleanDeleteClearSpaceRegenerableImages, Strings.Settings_ClearThumbnailCache, Strings.Settings_ThumbnailCacheCleared, Strings.Settings_Empty),
            new(this, storage.VpkIndex, Strings.Settings_VPKIndex,
                Strings.Settings_WhatEachVPKContainsTo,
                Strings.Settings_CleanDeleteClearSpaceRegenerableIndexdb, Strings.Settings_ClearVPKIndex, Strings.Settings_VPKIndexCleared, Strings.Settings_Empty2),
        ];

        _installation.ActionText = Strings.Settings_ChangeInstallation;
        _installation.Action = ChangeInstallationCommand;
        _writes.Action = DecideWritesCommand;
        _setup.Action = RunSetupCommand;
        _telemetry.SetPill(StatusKind.Prepared, Strings.Settings_None);
        _version.Value = VersionText();
        _dataFolder.Value = storage.DataRoot;
        _dataFolder.Detail = Strings.Settings_ChangingItIsNotAvailable;
        _dataFolder.ActionText = Strings.Settings_OpenDataFolder;
        _dataFolder.Action = OpenDataFolderCommand;

        Items =
        [
            _installation, _writes, _setup,
            _gameBanana, _choices[0],
            .. _caches.Select(cache => cache.Item), _store,
            .. _choices[6..],
            _choices[1], _choices[2],
            _choices[3],
            _choices[4], _choices[5],
            .. _consents.Where(item => item.Section == SettingsSection.Privacy), _telemetry,
            _isolationItem,
            .. appUpdate is null ? Array.Empty<SettingItem>() : [new AppUpdateSettingItem(appUpdate)],
            .. _consents.Where(item => item.Section == SettingsSection.Updates),
            _version, _dataFolder,
            new TextSettingItem(SettingsSection.About, Strings.Settings_FrogLockLicense, Strings.Settings_GNUGeneralPublicLicenseVersion,
                Strings.Settings_LicenseGplCopyleftFreeSoftware, () => Licenses.Read(Licenses.License)),
            new TextSettingItem(SettingsSection.About, Strings.Settings_Notices, Strings.Settings_CopyrightThirdpartyTrademarksAndThe,
                Strings.Settings_NoticeNoticesTrademarksValveFonts, () => Licenses.Read(Licenses.Notice)),
            new TextSettingItem(SettingsSection.About, Strings.Settings_ThirdpartyComponents,
                Strings.Settings_EveryComponentThatShipsWith, Strings.Settings_LicensesThirdPartyDependenciesAvalonia,
                () => Licenses.Read(Licenses.ThirdParty)),
        ];
        SelectedSection = Sections[0];
        ShowSetup();
    }

    public static IReadOnlyList<SectionEntry> Sections =>
    [
        new(SettingsSection.Game, Strings.Common_Game),
        new(SettingsSection.Providers, Strings.Settings_Providers),
        new(SettingsSection.Downloads, Strings.Settings_Downloads,
            Strings.Settings_WhatFrogLockKeepsOnYour),
        new(SettingsSection.Startup, Strings.Settings_StartupAndClosing),
        new(SettingsSection.Appearance, Strings.Settings_Appearance),
        new(SettingsSection.Language, Strings.Settings_Language),
        new(SettingsSection.Accessibility, Strings.Settings_Accessibility),
        new(SettingsSection.Privacy, Strings.Settings_Privacy,
            Strings.Settings_WhatLeavesYourComputerToday),
        new(SettingsSection.Security, Strings.Settings_Security),
        new(SettingsSection.Updates, Strings.Settings_Updates),
        new(SettingsSection.About, Strings.Settings_About),
    ];

    public IReadOnlyList<SettingItem> Items { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleItems))]
    public partial SectionEntry SelectedSection { get; set; }

    public IReadOnlyList<SettingItem> VisibleItems => [.. Items.Where(item => item.Section == SelectedSection.Section)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Results), nameof(IsSearching), nameof(HasNoResults), nameof(NoResultsText))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    public IReadOnlyList<SearchResult> Results => IsSearching
        ? [.. Items.Where(item => item.Matches(Search)).Select(item => new SearchResult(item, Sections.First(section => section.Section == item.Section).Title, RevealCommand))]
        : [];

    public bool HasNoResults => IsSearching && Results.Count == 0;

    public string NoResultsText => Localized.Format(Strings.Settings_NoSettingMatches, Search.Trim());

    public event Action<SettingItem>? RevealRequested;

    public Func<string, Task>? OpenFolder { get; set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _installations.PropertyChanged += OnInstallationsChanged;
        _overlays.PropertyChanged += OnOverlaysChanged;
        if (_isolation is not null)
        {
            _isolation.PropertyChanged += OnIsolationChanged;
        }

        Refresh();
    }

    protected override void OnDeactivated()
    {
        _installations.PropertyChanged -= OnInstallationsChanged;
        _overlays.PropertyChanged -= OnOverlaysChanged;
        if (_isolation is not null)
        {
            _isolation.PropertyChanged -= OnIsolationChanged;
        }
    }

    public void ShowSection(SettingsSection section)
    {
        Search = "";
        SelectedSection = Sections.First(entry => entry.Section == section);
    }

    [RelayCommand]
    private void Reveal(SettingItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var other in Items)
        {
            other.IsRevealed = other == item;
        }

        Search = "";
        SelectedSection = Sections.First(section => section.Section == item.Section);
        RevealRequested?.Invoke(item);
    }

    [RelayCommand]
    private void RevealFirst()
    {
        if (Results.Count > 0)
        {
            Reveal(Results[0].Item);
        }
    }

    [RelayCommand]
    private void ClearSearch() => Search = "";

    [RelayCommand]
    private void ChangeInstallation() => _overlays.Open(new OnboardingRoute());

    [RelayCommand]
    private void RunSetup() => _overlays.Open(new OnboardingRoute(
        _settings.Get(SettingsRegistry.Setup) == SetupProgress.Finished ? OnboardingEntry.Repeat : OnboardingEntry.Resume));

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DecideWritesAsync()
    {
        var granted = _installations.Writes is null;
        await _installations.DecideWritesAsync(granted, _loads);
        _writes.Notice = granted ? null : Strings.Settings_WritePermissionWithdrawn;
        SettingItems.ShowWrites(_writes, _installations);
        if (granted)
        {
            await _applyWaiting.ExecuteAsync();
        }
    }

    [RelayCommand]
    private Task OpenDataFolderAsync() => OpenFolder?.Invoke(_storage.DataRoot) ?? Task.CompletedTask;

    private void Refresh()
    {
        SettingItems.ShowInstallation(_installation, _installations);
        SettingItems.ShowWrites(_writes, _installations);
        SettingItems.ShowIsolation(_isolationItem, _isolation);
        ShowSetup();
        ShowProvider();
        foreach (var choice in _choices)
        {
            choice.Refresh();
        }

        foreach (var consent in _consents)
        {
            consent.Refresh();
        }

        Loading = MeasureAsync(_loads);
    }

    private async Task MeasureAsync(CancellationToken cancellationToken)
    {
        var (caches, store) = await Task.Run(() => (_caches.Select(cache => cache.Cache.Measure()).ToList(), _storage.Store()), cancellationToken);
        foreach (var (cache, bytes) in _caches.Zip(caches))
        {
            cache.Show(bytes);
        }

        _store.Value = Localized.Format(Strings.Settings_InFiles, Formats.Size(store.Bytes), Formats.Count(store.Artifacts));
        _store.Detail = store.Unreferenced == 0
            ? Strings.Settings_EachFileIsUsedBy
            : Localized.Format(Strings.Settings_FilesAreNoLongerUsed, Formats.Count(store.Unreferenced), Formats.Size(store.UnreferencedBytes));
    }

    private void ShowSetup()
    {
        var progress = _settings.Get(SettingsRegistry.Setup);
        switch (progress)
        {
            case SetupProgress.Finished:
                _setup.SetPill(StatusKind.Applied, Strings.Settings_Finished);
                _setup.ActionText = Strings.Settings_RepeatInitialSetup;
                break;
            case SetupProgress.NotStarted:
                _setup.SetPill(StatusKind.Prepared, Strings.Settings_NotStarted);
                _setup.ActionText = Strings.Settings_StartInitialSetup;
                break;
            default:
                _setup.SetPill(StatusKind.Pending, Localized.Format(Strings.Settings_UnfinishedStepOf, (int)progress, SetupSteps));
                _setup.ActionText = Strings.Settings_ContinueInitialSetup;
                break;
        }
    }

    private void ShowProvider()
    {
        if (_access.IsSample)
        {
            _gameBanana.SetPill(StatusKind.Prepared, Strings.Settings_SampleData);
            _gameBanana.Detail = Strings.Settings_ExploreShowsSyntheticResponsesWritten;
        }
        else
        {
            _gameBanana.SetPill(StatusKind.Applied, Strings.Settings_CatalogAndImages);
            _gameBanana.Detail = Strings.Settings_GameBananaCatalogAndImagesDetail;
        }
    }

    private static string VersionText()
    {
        var assembly = typeof(SettingsViewModel).Assembly;
        var version = assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var commit = informational?.Split('+') is [_, var revision, ..] && revision.Length >= 8 ? revision[..8] : null;
        return commit is null ? Localized.Format(Strings.Settings_FrogLock, version) : Localized.Format(Strings.Settings_FrogLock2, version, commit);
    }

    private void OnInstallationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        SettingItems.ShowInstallation(_installation, _installations);
        SettingItems.ShowWrites(_writes, _installations);
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e) => SettingItems.ShowIsolation(_isolationItem, _isolation);

    private sealed class CacheSetting
    {
        private readonly SettingsViewModel _screen;
        private readonly string _done;
        private readonly string _empty;
        private long _bytes;

        public CacheSetting(SettingsViewModel screen, RegenerableCache cache, string title, string consequence, string keywords, string actionText, string done,
            string empty)
        {
            _screen = screen;
            _done = done;
            _empty = empty;
            Cache = cache;
            Clear = new AsyncRelayCommand(ClearAsync, () => _bytes > 0);
            Item = new StatusSettingItem(SettingsSection.Downloads, title, consequence, keywords) { ActionText = actionText, Action = Clear };
        }

        public RegenerableCache Cache { get; }

        public StatusSettingItem Item { get; }

        public AsyncRelayCommand Clear { get; }

        public void Show(long bytes)
        {
            _bytes = bytes;
            Item.Value = bytes > 0 ? Formats.Size(bytes) : _empty;
            Clear.NotifyCanExecuteChanged();
        }

        private async Task ClearAsync()
        {
            var freed = await Cache.Clear(_screen._loads);
            Item.Detail = Localized.Format(Strings.Settings_FreedYourLibraryYourProfiles, _done, Formats.Size(freed));
            await _screen.MeasureAsync(_screen._loads);
        }
    }

    private void OnOverlaysChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Overlays.Current) && _overlays.Current is null)
        {
            Refresh();
        }
    }
}

public sealed record SearchResult(SettingItem Item, string SectionTitle, System.Windows.Input.ICommand Reveal)
{
    public string AccessibleName => Localized.Format(Strings.Settings_In, Item.Title, SectionTitle);
}
