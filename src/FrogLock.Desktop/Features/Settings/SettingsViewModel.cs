using System.ComponentModel;
using System.Data.Common;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Onboarding;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class SettingsViewModel : ScreenViewModel
{
    private readonly InstallationState _installations;
    private readonly IsolationState? _isolation;
    private readonly StorageReadings _storage;
    private readonly Overlays _overlays;
    private readonly ApplyWaiting _applyWaiting;
    private readonly UpdateSetting _update;
    private readonly RepeatSetup _repeat;
    private readonly INavigator _navigator;
    private readonly AppUpdateState? _appUpdate;
    private readonly ILogger<SettingsViewModel> _logger;

    private readonly StatusSettingItem _installation = SettingItems.Installation();
    private readonly GamePermissionSettingItem _writes;
    private readonly GamePermissionSettingItem _configWrites;
    private readonly StatusSettingItem _setup = new(SettingsSection.Game, Strings.Settings_InitialSetup,
        Strings.Settings_SetupLine, Strings.Settings_OnboardingWizardFirstRunStart) { Icon = "IconUpdated" };
    private readonly StatusSettingItem _tools = new(SettingsSection.Game, Strings.Common_Tools,
        Strings.Settings_ToolsLine, Strings.Settings_ToolsKeywords) { Icon = "IconTools" };
    private readonly ChoiceSettingItem _language;
    private readonly ChoiceSettingItem _keepInBackground;
    private readonly ChoiceSettingItem? _openWithWindows;
    private readonly ChoiceSettingItem _theme;
    private readonly ChoiceSettingItem _textSize;
    private readonly ChoiceSettingItem[] _choices;
    private readonly CacheSetting[] _caches;
    private readonly StatusSettingItem _downloaded = new(SettingsSection.Storage, Strings.Settings_DownloadedMods,
        Strings.Settings_DownloadedModsLine, Strings.Settings_DownloadedModsKeywords) { Icon = "IconPackage" };
    private readonly ConsentSettingItem[] _consents;
    private readonly StatusSettingItem _telemetry = new(SettingsSection.Privacy, Strings.Settings_Telemetry,
        Strings.Settings_TelemetryLine, Strings.Settings_StatisticsUsageAnalyticsErrorsData) { Icon = "IconCloudOff" };
    private readonly StatusSettingItem _isolationItem = SettingItems.Isolation();
    private readonly string _installed;
    private readonly SettingItem _version;
    private readonly StatusSettingItem _dataFolder = new(SettingsSection.Storage, Strings.Settings_DataFolder, "", Strings.Settings_PathDataFolderLibrarydbMove)
    {
        Icon = "IconFolder",
        More = $"{Strings.Settings_YourLibraryLibrarydbTheMod} {Strings.Settings_ChangingItIsNotAvailable}",
    };

    private CancellationToken _loads;
    private SettingItem? _toReveal;

    public SettingsViewModel(InstallationState installations, IsolationState? isolation, CurrentSettings settings, UpdateSetting update,
        RecordConsent consent, CatalogAccess access, StorageReadings storage, DownloadedModsViewModel downloaded, Overlays overlays, ApplyWaiting applyWaiting, RepeatSetup repeat,
        INavigator navigator, ILogger<SettingsViewModel> logger, AppUpdateState? appUpdate = null, ILoginStartup? loginStartup = null)
    {
        _installations = installations;
        _applyWaiting = applyWaiting;
        _update = update;
        _isolation = isolation;
        _repeat = repeat;
        _navigator = navigator;
        _storage = storage;
        Downloaded = downloaded;
        downloaded.OpenGame = () => ShowSection(SettingsSection.Game);
        _overlays = overlays;
        _appUpdate = appUpdate;
        _logger = logger;
        _writes = SettingItems.Writes(installations, DecideWritesAsync);
        _configWrites = SettingItems.ConfigWrites(installations, DecideConfigWritesAsync);
        _language = SettingItems.Language(settings, update);
        _keepInBackground = SettingItems.KeepInBackground(settings, update);
        _openWithWindows = loginStartup is null ? null : SettingItems.OpenWithWindows(loginStartup, _keepInBackground);
        _theme = SettingItems.Theme(settings, update);
        _textSize = SettingItems.TextSize(settings, update);
        _choices =
        [
            _language, _keepInBackground,
            .. _openWithWindows is null ? Array.Empty<ChoiceSettingItem>() : [_openWithWindows],
            SettingItems.AdultContent(settings, update),
            _theme, _textSize, SettingItems.Contrast(settings, update), SettingItems.Motion(settings, update),
        ];
        _consents =
        [
            .. DataFlowDisclosure.OnScreen.Select((disclosure, index) => new ConsentSettingItem(disclosure, settings, consent)
            {
                Heading = index == 0 ? Strings.Settings_WhatLeavesYourComputer : null,
            }),
        ];
        _caches =
        [
            new(this, storage.Thumbnails, "IconPicture", Strings.Settings_ThumbnailCache, Strings.Settings_ThumbnailsLine,
                Strings.Settings_CleanDeleteClearSpaceRegenerableImages, Strings.Settings_Empty, heading: Strings.Settings_CachesHeading),
            new(this, storage.Catalog, "IconCollection", Strings.Settings_CatalogCache, Strings.Settings_CatalogLine,
                Strings.Settings_CleanDeleteClearSpaceRegenerable, Strings.Settings_Empty),
            new(this, storage.VpkIndex, "IconRows", Strings.Settings_VPKIndex, Strings.Settings_IndexLine,
                Strings.Settings_CleanDeleteClearSpaceRegenerableIndexdb, Strings.Settings_Empty2, Strings.Settings_IndexMore),
        ];

        _installation.Action = ChangeInstallationCommand;
        _setup.ActionText = Strings.Settings_RepeatInitialSetup;
        _setup.Action = RunSetupCommand;
        _tools.ActionText = Strings.Settings_Open;
        _tools.Action = OpenToolsCommand;
        _telemetry.SetPill(StatusKind.Prepared, Strings.Settings_None);
        _installed = appUpdate?.Installed.Text ?? InformationalVersion().Split('+')[0];
        _version = appUpdate is null
            ? new StatusSettingItem(SettingsSection.App, Localized.Format(Strings.Settings_VersionNumber, _installed), "", Strings.Settings_AboutVersionBuild)
            {
                Icon = "IconLayers",
                Value = Build(),
            }
            : new AppUpdateSettingItem(appUpdate, () => ShowFlow(DataFlow.AppUpdates), Build());
        _dataFolder.Value = storage.DataRoot;
        _dataFolder.ActionText = Strings.Settings_Open;
        _dataFolder.Action = OpenDataFolderCommand;

        Items =
        [
            .. _choices,
            _installation, _writes, _configWrites, _setup, _tools,
            .. _consents, _telemetry, _isolationItem,
            _downloaded, .. _caches.Select(cache => cache.Item), _dataFolder,
            _version,
            new TextSettingItem(SettingsSection.App, Strings.Settings_FrogLockLicense, Strings.Settings_GNUGeneralPublicLicenseVersion,
                Strings.Settings_LicenseGplCopyleftFreeSoftware, () => Licenses.Read(Licenses.License)) { Icon = "IconLicense" },
            new TextSettingItem(SettingsSection.App, Strings.Settings_Notices, Strings.Settings_CopyrightThirdpartyTrademarksAndThe,
                Strings.Settings_NoticeNoticesTrademarksValveFonts, () => Licenses.Read(Licenses.Notice)) { Icon = "IconCopyright" },
            new TextSettingItem(SettingsSection.App, Strings.Settings_ThirdpartyComponents,
                Strings.Settings_EveryComponentThatShipsWith, Strings.Settings_LicensesThirdPartyDependenciesAvalonia,
                () => Licenses.Read(Licenses.ThirdParty)) { Icon = "IconArchive" },
        ];
        Groups =
        [
            new(SettingsSection.General, Strings.Settings_General, Strings.Settings_GeneralWhat, Strings.Settings_GeneralNote, "IconSliders"),
            new(SettingsSection.Look, Strings.Settings_Appearance, Strings.Settings_AppearanceWhat, Strings.Settings_AppearanceNote, "IconAppearance"),
            new(SettingsSection.Game, Strings.Common_Game, Strings.Settings_GameWhat, Strings.Settings_GameNote, "IconGamepad"),
            new(SettingsSection.Privacy, Strings.Settings_PrivacyAndSecurity,
                access.IsSample ? $"{Strings.Settings_PrivacyWhat} {Strings.Settings_ExploreShowsSyntheticResponsesWritten}" : Strings.Settings_PrivacyWhat,
                Strings.Settings_PrivacyNote, "IconEyeOff"),
            new(SettingsSection.Storage, Strings.Settings_Storage, Strings.Settings_StorageWhat, Strings.Settings_StorageNote, "IconDrive"),
            new(SettingsSection.App, "FrogLock", Strings.Settings_AppWhat, Strings.Settings_AppNote, "IconWindow"),
        ];
        SelectedGroup = Groups[0];
        foreach (var group in Groups)
        {
            var part = "";
            foreach (var item in Items.Where(item => item.Section == group.Section))
            {
                part = item.Heading ?? part;
                item.Place = $"{group.Title} {part}";
            }
        }

        foreach (var item in _choices.Concat<SettingItem>(_consents))
        {
            item.PropertyChanged += OnDecided;
        }

        Summarize();
    }

    public IReadOnlyList<SettingsGroup> Groups { get; }

    public DownloadedModsViewModel Downloaded { get; }

    public IReadOnlyList<SettingItem> Items { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleItems), nameof(ShowsStorage), nameof(ListSelection))]
    public partial SettingsGroup SelectedGroup { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsList), nameof(ShowsPage), nameof(ListSelection))]
    public partial bool IsOneColumn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsList), nameof(ShowsPage), nameof(ListSelection))]
    public partial bool IsPageOpen { get; private set; }

    public bool ShowsList => !IsOneColumn || !(IsPageOpen || IsSearching);

    public bool ShowsPage => !IsOneColumn || IsPageOpen || IsSearching;

    public SettingsGroup? ListSelection
    {
        get => IsSearching || (IsOneColumn && !IsPageOpen) ? null : SelectedGroup;
        set
        {
            if (value is not null)
            {
                ShowSection(value.Section);
            }
        }
    }

    public bool ShowsStorage => SelectedGroup.Section == SettingsSection.Storage;

    public IReadOnlyList<SettingItem> VisibleItems => [.. Items.Where(item => item.Section == SelectedGroup.Section && item != _downloaded)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Results), nameof(IsSearching), nameof(HasNoResults), nameof(NoResultsText), nameof(CountText), nameof(ListSelection),
        nameof(ShowsList), nameof(ShowsPage))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    public IReadOnlyList<SearchResult> Results => IsSearching
        ? [.. Items.Where(item => item.Matches(Search)).Select(item => new SearchResult(item, GroupOf(item.Section).Title, RevealCommand))]
        : [];

    public bool HasNoResults => IsSearching && Results.Count == 0;

    public string NoResultsText => Localized.Format(Strings.Settings_NoSettingMatches, Search.Trim());

    public string CountText => Results.Count == 1 ? Strings.Config_OneResult : Localized.Format(Strings.Config_Results, Formats.Count(Results.Count));

    public event Action? RevealRequested;

    public Func<string, Task>? OpenFolder { get; set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal override object? Whereabouts => IsOneColumn && IsPageOpen ? SelectedGroup.Section : null;

    internal override void ReturnToPlace(object? place)
    {
        if (Equals(place, Whereabouts))
        {
            return;
        }

        if (place is SettingsSection section)
        {
            Enter(section);
        }
        else if (IsOneColumn)
        {
            CloseToList();
        }
    }

    internal override void ReturnToStart()
    {
        Enter(Groups[0].Section);
        IsPageOpen = false;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _installations.PropertyChanged += OnInstallationsChanged;
        _overlays.PropertyChanged += OnOverlaysChanged;
        Downloaded.PropertyChanged += OnDownloadedChanged;
        Downloaded.Enter(loads);
        if (_isolation is not null)
        {
            _isolation.PropertyChanged += OnIsolationChanged;
        }

        if (_appUpdate is not null)
        {
            _appUpdate.PropertyChanged += OnAppUpdateChanged;
        }

        foreach (var cache in _caches)
        {
            cache.Describe();
        }

        foreach (var permission in Items.OfType<PermissionSettingItem>())
        {
            permission.ForgetFailure();
        }

        Refresh();
    }

    protected override void OnDeactivated()
    {
        _installations.PropertyChanged -= OnInstallationsChanged;
        _overlays.PropertyChanged -= OnOverlaysChanged;
        Downloaded.PropertyChanged -= OnDownloadedChanged;
        Downloaded.Leave();
        if (_isolation is not null)
        {
            _isolation.PropertyChanged -= OnIsolationChanged;
        }

        if (_appUpdate is not null)
        {
            _appUpdate.PropertyChanged -= OnAppUpdateChanged;
        }
    }

    public void ShowSection(SettingsSection section) => OpenPage(section);

    internal void StayOnPage() => IsPageOpen |= !IsOneColumn && !IsSearching;

    private void OpenPage(SettingsSection section, SettingItem? revealed = null)
    {
        if (IsOneColumn)
        {
            _navigator.NavigateTo(new SettingsRoute(), section);
        }

        Enter(section, revealed);
    }

    private void Enter(SettingsSection section, SettingItem? revealed = null)
    {
        MarkRevealed(revealed);
        SelectedGroup = GroupOf(section);
        IsPageOpen = true;
        Search = "";
    }

    [RelayCommand]
    private void ClosePage()
    {
        if (!_navigator.GoBackTo(new SettingsRoute(), null))
        {
            CloseToList();
        }
    }

    private void CloseToList()
    {
        MarkRevealed(null);
        Search = "";
        IsPageOpen = false;
    }

    internal bool IsDownloaded(SettingItem item) => item == _downloaded;

    public void ShowVersion() => Reveal(_version);

    public void ShowFlow(DataFlow flow) => Reveal(_consents.Single(item => item.Disclosure.Flow == flow));

    internal SettingItem? TakeRevealed()
    {
        var item = _toReveal;
        _toReveal = null;
        return item;
    }

    private void MarkRevealed(SettingItem? item)
    {
        _toReveal = item;
        foreach (var each in Items)
        {
            each.IsRevealed = each == item;
        }
    }

    private SettingsGroup GroupOf(SettingsSection section) => Groups.First(group => group.Section == section);

    [RelayCommand]
    private void Reveal(SettingItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        OpenPage(item.Section, item);
        RevealRequested?.Invoke();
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
    private void OpenTools() => _navigator.NavigateTo(new ToolsRoute());

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RunSetupAsync()
    {
        _setup.Notice = null;
        if (!await _repeat.ExecuteAsync(CancellationToken.None))
        {
            _setup.Notice = Strings.Settings_NothingLeftToSetUp;
        }
    }

    private async Task DecideWritesAsync(bool granted)
    {
        if (!granted)
        {
            await AnswerAsync();
            await _installations.DecideWritesAsync(granted: false, CancellationToken.None);
            return;
        }

        await _installations.DecideWritesAsync(granted: true, CancellationToken.None);
        try
        {
            await AnswerAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            AnswerNotSavedLog(_logger, exception);
        }

        await _applyWaiting.ExecuteAsync();
    }

    private Task AnswerAsync() => _update.ExecuteAsync(SettingsRegistry.WritePermissionAnswered, true, CancellationToken.None);

    private Task DecideConfigWritesAsync(bool granted) => _installations.DecideConfigWritesAsync(granted, CancellationToken.None);

    [RelayCommand]
    private Task OpenDataFolderAsync() => OpenFolder?.Invoke(_storage.DataRoot) ?? Task.CompletedTask;

    private void Refresh()
    {
        SettingItems.ShowInstallation(_installation, _installations);
        _writes.Refresh();
        _configWrites.Refresh();
        SettingItems.ShowIsolation(_isolationItem, _isolation);
        foreach (var choice in _choices)
        {
            choice.Refresh();
        }

        foreach (var consent in _consents)
        {
            consent.Refresh();
        }

        Summarize();
        Loading = ShowsStorage ? Task.WhenAll(MeasureAsync(_loads), Downloaded.LookAsync()) : MeasureAsync(_loads);
    }

    partial void OnSelectedGroupChanged(SettingsGroup value) => LookAgain();

    private void LookAgain()
    {
        if (IsActive && ShowsStorage)
        {
            Loading = Task.WhenAll(Loading, Downloaded.LookAsync());
        }
    }

    private async Task MeasureAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(MeasureCachesAsync(cancellationToken), Downloaded.MeasureAsync(cancellationToken));
    }

    private async Task MeasureCachesAsync(CancellationToken cancellationToken)
    {
        var sizes = await Task.Run(() => _caches.Select(cache => cache.Cache.Measure()).ToList(), cancellationToken);
        foreach (var (cache, bytes) in _caches.Zip(sizes))
        {
            cache.Show(bytes);
        }
    }

    private void Summarize()
    {
        foreach (var group in Groups)
        {
            (group.Summary, group.NeedsAttention) = group.Section switch
            {
                SettingsSection.General => (GroupSummaries.General(_language, _keepInBackground), false),
                SettingsSection.Look => (GroupSummaries.Look(_theme, _textSize), false),
                SettingsSection.Game => GroupSummaries.Game(_installations),
                SettingsSection.Privacy => GroupSummaries.Privacy(_consents, _isolation),
                SettingsSection.Storage => (GroupSummaries.Storage(Downloaded.Bytes), false),
                _ => GroupSummaries.App(_version, _installed),
            };
        }
    }

    private static string InformationalVersion() =>
        typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    private static string? Build() => InformationalVersion().Split('+') is [_, { Length: >= 8 } commit, ..]
        ? Localized.Format(Strings.Settings_Build, commit[..8])
        : null;

    private void OnInstallationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        SettingItems.ShowInstallation(_installation, _installations);
        _writes.Refresh();
        _configWrites.Refresh();
        Summarize();
        if (e.PropertyName == nameof(InstallationState.Selected))
        {
            LookAgain();
        }
    }

    private void OnDownloadedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadedModsViewModel.Bytes))
        {
            Summarize();
        }
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e)
    {
        SettingItems.ShowIsolation(_isolationItem, _isolation);
        Summarize();
        if (e.PropertyName == nameof(IsolationState.IsAvailable))
        {
            LookAgain();
        }
    }

    private void OnAppUpdateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppUpdateState.Last) or nameof(AppUpdateState.Phase))
        {
            Summarize();
        }
    }

    private void OnDecided(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == _keepInBackground && e.PropertyName == nameof(ChoiceSettingItem.Selected))
        {
            _openWithWindows?.Refresh();
        }

        if (e.PropertyName is nameof(ChoiceSettingItem.Selected) or nameof(ConsentSettingItem.IsAllowed))
        {
            if (sender is ConsentSettingItem { Disclosure.Flow: DataFlow.AppUpdates })
            {
                _appUpdate?.PermissionChanged();
            }

            Summarize();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "El permiso para escribir en el juego quedó dado, pero no se pudo guardar que ya se respondió.")]
    private static partial void AnswerNotSavedLog(ILogger logger, Exception exception);

    private sealed class CacheSetting
    {
        private readonly SettingsViewModel _screen;
        private readonly string _line;
        private readonly string _empty;
        private long _bytes;

        public CacheSetting(SettingsViewModel screen, RegenerableCache cache, string icon, string title, string line, string keywords, string empty,
            string? more = null, string? heading = null)
        {
            _screen = screen;
            _line = line;
            _empty = empty;
            Cache = cache;
            Clear = new AsyncRelayCommand(ClearAsync, () => _bytes > 0);
            Item = new StatusSettingItem(SettingsSection.Storage, title, line, keywords) 
            {
                Icon = icon,
                Heading = heading,
                More = more,
                ActionText = Strings.Settings_Clear,
                Action = Clear,
            };
        }

        public RegenerableCache Cache { get; }

        public StatusSettingItem Item { get; }

        public AsyncRelayCommand Clear { get; }

        public void Describe() => Item.Line = _line;

        public void Show(long bytes)
        {
            _bytes = bytes;
            Item.Figure = bytes > 0 ? Formats.Size(bytes) : _empty;
            Clear.NotifyCanExecuteChanged();
        }

        private async Task ClearAsync()
        {
            var freed = await Cache.Clear(_screen._loads);
            Item.Line = Localized.Format(Strings.Settings_Freed, Formats.Size(freed));
            await _screen.MeasureCachesAsync(_screen._loads);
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
