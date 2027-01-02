using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Media;
using FrogLock.Core.Settings;

namespace FrogLock.Desktop.Theme;

public sealed record Appearance(ThemePreference Theme, ContrastPreference Contrast, TextSize TextSize, MotionPreference Motion)
{
    private static readonly string[] _typeScale =
    [
        "ControlContentThemeFontSize", "FontSizeScreenTitle", "FontSizePanelTitle", "FontSizeBody", "FontSizeRow", "FontSizeLabel",
        "FontSizeMeta", "FontSizeNav", "FontSizeMono", "LineHeightScreenTitle", "LineHeightPanelTitle", "LineHeightBody", "LineHeightRow", "LineHeightMeta",
        "RowHeightComfortable", "NavItemHeight", "IconRow", "IconBar", "IconMark", "IconPlate", "BrandMarkSize", "BrandWordmarkHeight",
        "FontSizeDisplay", "FontSizeCardTitle", "FontSizeStat", "LineHeightDisplay", "LineHeightCardTitle", "LineHeightStat", "ActivityCardHeight",
        "DownloadsHistoryMinWidth", "DownloadsSizeWidth",
        "LibraryCardHeight", "ProfileModCardHeight", "LoadOrderRowHeight", "LibraryListRowHeight", "FontSizeRank",
        "StatsHeroRowHeight", "StatsTimeWidth", "StatsCountWidth", "StatsDifferenceWidth", "StatsPairMinWidth", "StatsAsideMinWidth",
        "StatsTrioMinWidth", "StatsFigureMinWidth", "StatsRivalMinWidth",
        "FontSizeStatsTitle", "FontSizeStatsFigure", "FontSizeStatsTeam", "FontSizeStatsPlace", "FontSizeStatsHero", "FontSizeStatsPlayer", "FontSizeStatsBig",
        "FontSizeStatsKills", "FontSizeStatsLine", "StatsSoulsWidth", "StatsValueWidth", "StatsStandingWidth", "StatsStripMinWidth", "StatsTeamMinWidth", "ConfigNowWidth", "StatsPlacesMinWidth", "StatsNumbersMinWidth", "StatsGutter", "StatsPlaceWidth",
        "HomeStatusHeight", "HomeStatusTallHeight", "HomeStatusTallBelow", "HomeWaitingTallWidth", "HomeStatusProfileRoom", "HomeBannerTitleLine", "FontSizeHomeWideTitle", "HomeBannerWideTitleLine", "FontSizeHomeHero", "HomeHeroNameLine", "HomeTabLabelMinWidth", "HomeHeaderRoom",
        "SettingsIconSize", "SettingsWordsMinWidth",
    ];

    private const string StatsLeanStyle = "StatsLeanStyle";

    private const string ScrollBarsAutoHide = "ScrollBarsAutoHide";

    public static Appearance Default { get; } = new(ThemePreference.System, ContrastPreference.System, TextSize.Normal, MotionPreference.Full);

    public static double Scale(TextSize size) => Scale(Application.Current!, size);

    public static Appearance Of(CurrentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.Get(SettingsRegistry.Theme), settings.Get(SettingsRegistry.Contrast), settings.Get(SettingsRegistry.TextSize),
            settings.Get(SettingsRegistry.Motion));
    }

    public static void Follow(Application application, Func<Appearance> current)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(current);
        current().ApplyTo(application);
        if (application.PlatformSettings is { } settings)
        {
            settings.ColorValuesChanged += (_, values) =>
            {
                var appearance = current();
                application.RequestedThemeVariant = HighContrast.VariantFor(values, appearance.Theme, appearance.Contrast);
            };
        }
    }

    public void ApplyTo(Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        application.RequestedThemeVariant = HighContrast.VariantFor(application.PlatformSettings?.GetColorValues(), Theme, Contrast);
        ScaleText(application);
        StraightenText(application);
        if (Motion == MotionPreference.Reduced)
        {
            application.Resources[ScrollBarsAutoHide] = false;
            application.Resources[Desktop.Theme.Motion.FadeTransitions] = new Transitions();
            application.Resources[Desktop.Theme.Motion.MoveTransitions] = new Transitions();
        }
        else
        {
            application.Resources.Remove(ScrollBarsAutoHide);
            application.Resources.Remove(Desktop.Theme.Motion.FadeTransitions);
            application.Resources.Remove(Desktop.Theme.Motion.MoveTransitions);
        }
    }

    private void ScaleText(Application application)
    {
        var factor = Scale(application, TextSize);
        foreach (var key in _typeScale)
        {
            if (factor == 1)
            {
                application.Resources.Remove(key);
            }
            else
            {
                application.Resources[key] = Token(application, key) * factor;
            }
        }
    }

    private static void StraightenText(Application application)
    {
        if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "zh" or "ja" or "ko")
        {
            application.Resources[StatsLeanStyle] = FontStyle.Normal;
        }
        else
        {
            application.Resources.Remove(StatsLeanStyle);
        }
    }

    private static double Scale(Application application, TextSize size) => size switch
    {
        TextSize.Large => Token(application, "TextScaleLarge"),
        TextSize.Larger => Token(application, "TextScaleLarger"),
        _ => 1,
    };

    private static double Token(Application application, string key) =>
        application.Styles.TryGetResource(key, null, out var value) && value is double number ? number : throw new KeyNotFoundException(key);
}
