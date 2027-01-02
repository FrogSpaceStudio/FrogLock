using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public sealed record DataFlowDisclosure(DataFlow Flow, string Title, string Line, string Withdrawn, string Icon, string Host, string Sends, string Keywords)
{
    public static IReadOnlyList<DataFlowDisclosure> All =>
    [
        new(DataFlow.GameBananaCatalog, Strings.Settings_FlowCatalog, Strings.Settings_FlowCatalogLine, Strings.Settings_FlowCatalogWithdrawn, "IconFindMods", "gamebanana.com",
            Strings.Settings_WhatYouSearchForThe,
            Strings.Settings_ExploreSearchNetworkInternetPermission),
        new(DataFlow.GameBananaDownloads, Strings.Settings_FlowDownloads, Strings.Settings_FlowDownloadsLine, Strings.Settings_FlowDownloadsWithdrawn, "IconTrayDown",
            "gamebanana.com, files.gamebanana.com, filecacheNN.gamebanana.com",
            Strings.Settings_TheNumberOfTheMod,
            Strings.Settings_DownloadsInstallNetworkInternetPermission),
        new(DataFlow.GameBananaImages, Strings.Settings_FlowImages, Strings.Settings_FlowImagesLine, Strings.Settings_FlowImagesWithdrawn, "IconImage", "images.gamebanana.com",
            Strings.Settings_TheAddressOfEachImage,
            Strings.Settings_ThumbnailsImagesNetworkInternetPermission),
        new(DataFlow.AppUpdates, Strings.Settings_FlowUpdates, Strings.Settings_FlowUpdatesLine, Strings.Settings_FlowUpdatesWithdrawn, "IconUpdate",
            "github.com, release-assets.githubusercontent.com",
            Strings.AppUpdate_Sends, Strings.AppUpdate_ConsentKeywords),
        new(DataFlow.DeadlockApiStats, Strings.Settings_FlowStats, Strings.Settings_FlowStatsLine, Strings.Settings_FlowStatsWithdrawn, "IconStats",
            "api.deadlock-api.com, assets-bucket.deadlock-api.com, avatars.steamstatic.com",
            Strings.Stats_ConsentSends, Strings.Stats_ConsentKeywords),
        new(DataFlow.GameBananaSounds, Strings.Settings_FlowSounds, Strings.Settings_FlowSoundsLine, Strings.Settings_FlowSoundsWithdrawn, "IconNote", "files.gamebanana.com",
            Strings.Settings_RequestSoundsSends, Strings.Settings_RequestSoundsKeywords),
        new(DataFlow.YouTubeVideos, Strings.Settings_FlowVideos, Strings.Settings_FlowVideosLine, Strings.Settings_FlowVideosWithdrawn, "IconPlay",
            "www.youtube-nocookie.com, i.ytimg.com",
            Strings.Settings_RequestVideosSends, Strings.Settings_RequestVideosKeywords),
    ];

    public static IReadOnlyList<DataFlowDisclosure> OnScreen =>
    [
        Of(DataFlow.GameBananaCatalog), Of(DataFlow.GameBananaDownloads), Of(DataFlow.GameBananaImages), Of(DataFlow.GameBananaSounds),
        Of(DataFlow.YouTubeVideos), Of(DataFlow.DeadlockApiStats), Of(DataFlow.AppUpdates),
    ];

    public static DataFlowDisclosure Of(DataFlow flow) => All.Single(disclosure => disclosure.Flow == flow);
}

public sealed class ConsentSettingItem : PermissionSettingItem
{
    private readonly CurrentSettings _settings;
    private readonly RecordConsent _consent;

    public ConsentSettingItem(DataFlowDisclosure disclosure, CurrentSettings settings, RecordConsent consent)
        : base(SettingsSection.Privacy, (disclosure ?? throw new ArgumentNullException(nameof(disclosure))).Title,
            $"{disclosure.Line} {disclosure.Keywords} {disclosure.Host}", Strings.Settings_PermissionWithdrawnFrogLockWillMake)
    {
        Icon = disclosure.Icon;
        Disclosure = disclosure;
        _settings = settings;
        _consent = consent;
        Refresh();
    }

    public DataFlowDisclosure Disclosure { get; }

    public ConsentDecision? Decision => _settings.Consent(Disclosure.Flow);

    public override bool IsAllowed => _settings.Allows(Disclosure.Flow);

    public override string Hosts => Disclosure.Host;

    protected override (string Line, string More) Describe()
    {
        var decided = Decision is { } decision
            ? Localized.Format(Strings.Settings_YouDecidedOnAt, Formats.LongDate(decision.DecidedAt), Formats.Time(decision.DecidedAt))
            : Strings.Settings_AllowedFromTheStart;
        return (IsAllowed ? Disclosure.Line : Disclosure.Withdrawn, $"{Disclosure.Sends} {decided}");
    }

    protected override Task DecideAsync(bool allowed) => _consent.ExecuteAsync(Disclosure.Flow, allowed, CancellationToken.None);
}
