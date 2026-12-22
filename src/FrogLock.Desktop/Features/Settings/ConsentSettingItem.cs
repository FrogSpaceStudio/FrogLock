using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public sealed record DataFlowDisclosure(DataFlow Flow, string Title, string Host, string Sends, string Keywords,
    SettingsSection Section = SettingsSection.Privacy)
{
    public static IReadOnlyList<DataFlowDisclosure> All =>
    [
        new(DataFlow.GameBananaCatalog, Strings.Settings_BrowseTheGameBananaCatalog, "gamebanana.com",
            Strings.Settings_WhatYouSearchForThe,
            Strings.Settings_ExploreSearchNetworkInternetPermission),
        new(DataFlow.GameBananaDownloads, Strings.Settings_DownloadModsFromGameBanana, "gamebanana.com, files.gamebanana.com, filecacheNN.gamebanana.com",
            Strings.Settings_TheNumberOfTheMod,
            Strings.Settings_DownloadsInstallNetworkInternetPermission),
        new(DataFlow.GameBananaImages, Strings.Settings_RequestCatalogImages, "images.gamebanana.com",
            Strings.Settings_TheAddressOfEachImage,
            Strings.Settings_ThumbnailsImagesNetworkInternetPermission),
        new(DataFlow.AppUpdates, Strings.Settings_CheckForFrogLockUpdates, "github.com, release-assets.githubusercontent.com",
            Strings.AppUpdate_Sends, Strings.AppUpdate_ConsentKeywords, SettingsSection.Updates),
        new(DataFlow.DeadlockApiStats, Strings.Stats_ConsentTitle, "api.deadlock-api.com, assets-bucket.deadlock-api.com, avatars.steamstatic.com",
            Strings.Stats_ConsentSends, Strings.Stats_ConsentKeywords),
    ];

    public static DataFlowDisclosure Of(DataFlow flow) => All.Single(disclosure => disclosure.Flow == flow);
}

public sealed partial class ConsentSettingItem : SettingItem
{
    private readonly CurrentSettings _settings;
    private readonly RecordConsent _consent;

    public ConsentSettingItem(DataFlowDisclosure disclosure, CurrentSettings settings, RecordConsent consent)
        : base(disclosure?.Section ?? SettingsSection.Privacy, (disclosure ?? throw new ArgumentNullException(nameof(disclosure))).Title,
            Localized.Format(Strings.Settings_SendsTo, disclosure.Host, disclosure.Sends), disclosure.Keywords + " " + disclosure.Host)
    {
        Disclosure = disclosure;
        _settings = settings;
        _consent = consent;
    }

    public DataFlowDisclosure Disclosure { get; }

    public ConsentDecision? Decision => _settings.Consent(Disclosure.Flow);

    public StatusKind DecisionKind => CanAllow ? StatusKind.Failed : StatusKind.Applied;

    public string DecisionText => CanAllow ? Strings.Settings_NotAllowed : Strings.Settings_Allowed;

    public string DecisionDetail => Decision switch
    {
        null => Strings.Settings_AllowedFromTheStart,
        { Granted: true } decision => Localized.Format(Strings.Settings_YouDecidedOnAt, Formats.LongDate(decision.DecidedAt), Formats.Time(decision.DecidedAt)),
        var decision => Localized.Format(Strings.Settings_YouDecidedOnAtNothing, Formats.LongDate(decision.DecidedAt), Formats.Time(decision.DecidedAt)),
    };

    public bool CanAllow => Decision is { Granted: false };

    public bool CanRevoke => !CanAllow;

    [ObservableProperty]
    public partial string? Note { get; private set; }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Decision));
        OnPropertyChanged(nameof(DecisionKind));
        OnPropertyChanged(nameof(DecisionText));
        OnPropertyChanged(nameof(DecisionDetail));
        OnPropertyChanged(nameof(CanAllow));
        OnPropertyChanged(nameof(CanRevoke));
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AllowAsync() => DecideAsync(granted: true, note: null);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RevokeAsync() => DecideAsync(granted: false,
        note: Strings.Settings_PermissionWithdrawnFrogLockWillMake);

    private async Task DecideAsync(bool granted, string? note)
    {
        await _consent.ExecuteAsync(Disclosure.Flow, granted, CancellationToken.None);
        Note = note;
        Refresh();
    }
}
