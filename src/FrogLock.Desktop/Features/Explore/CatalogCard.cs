using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CatalogCard : ObservableObject
{
    private readonly string _named;

    public CatalogCard(CatalogItem item, int index, bool concealed, RequestThumbnail? thumbnails = null, double pixelWidth = 220,
        IReadOnlyCollection<CatalogCategory>? tree = null)
    {
        Item = item;
        Index = index;
        IsConcealed = concealed;
        _thumbnails = thumbnails;
        Thumbnail = thumbnails is not null && (pixelWidth <= 220 ? item.ImageFor(pixelWidth) : item.QuickImage) is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card with { Blur = concealed })
            : null;
        Rating = item.Rating == ContentRating.Adult ? Strings.Explore_AdultContent : Strings.Common_Unrated;
        var updated = item.Updated ?? item.Added;
        var date = updated is { } at ? Localized.Format(Strings.Explore_UpdatedOn, Formats.LongDate(at)) : Strings.Common_DateNotAvailable;
        if (concealed)
        {
            Name = Strings.Explore_UnrevealedAdultContent;
            Byline = Strings.Explore_OpenTheModPageTo;
            Initials = "";
            Detail = Strings.Explore_AsDeclaredByGameBanana;
            Author = Strings.Explore_OpenTheModPageTo;
            ShortDate = "";
            _named = Strings.Explore_UnrevealedAdultContentPressEnter;
            return;
        }

        Name = item.Name;
        var category = item.Root is { } root && item.Category is { } leaf ? $"{root.Name} › {leaf.Name}" : item.Category?.Name;
        Byline = string.Join(" · ", new[] { item.Author ?? Strings.Common_AuthorNotAvailable, category }.OfType<string>());
        Category = category;
        Author = item.Author ?? Strings.Common_AuthorNotAvailable;
        Initials = Formats.Initials(item.Name);
        ShortDate = updated is { } shown ? Formats.LongDate(shown) : Strings.Common_NotAvailable;
        var sound = item.Id.Section == CatalogSection.Sound;
        ShowsViews = sound;
        var count = sound ? item.Metrics.Views : item.Metrics.Likes;
        MetricCount = count;
        Downloads = item.Metrics.Downloads;
        Tag = CatalogTag.Of(item, tree ?? []);
        var day = updated is null ? Strings.Common_DateNotAvailable : ShortDate;
        Detail = count is { } figure
            ? string.Join(" · ", day, Localized.Format(sound ? Strings.Explore_ViewsCount : Strings.Explore_LikesCount, Formats.Count(figure)))
            : day;
        _named = Localized.Format(Strings.Explore_By, Name, item.Author ?? Strings.Explore_AuthorNotAvailable, item.Category?.Name ?? Strings.Explore_NoCategory, Rating, date);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagText), nameof(IsHeroTag), nameof(HasTag), nameof(AccessibleName))]
    public partial CatalogTag? Tag { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? HeroIcon { get; private set; }

    private readonly RequestThumbnail? _thumbnails;

    partial void OnTagChanged(CatalogTag? value) =>
        HeroIcon = value?.HeroIcon is { } icon && _thumbnails is not null && !IsConcealed
            ? HeroIcon?.Image == icon ? HeroIcon : new ThumbnailSource(_thumbnails, icon, ThumbnailSpec.Icon)
            : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadsText), nameof(HasDownloads), nameof(AccessibleName))]
    public partial long? Downloads { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Metric), nameof(MetricValue), nameof(HasMetric), nameof(AccessibleName))]
    public partial long? MetricCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsInLibrary { get; set; }

    public string Rating { get; }

    public CatalogItem Item { get; }

    public int Index { get; }

    public bool IsConcealed { get; }

    public ThumbnailSource? Thumbnail { get; }

    public string Name { get; }

    public string Byline { get; }

    public string? Category { get; }

    public bool HasCategory => Category is not null;

    public string? TagText => Tag is null ? null : Tag.Hero ?? KindText(Tag.Kind);

    public bool HasTag => Tag is not null;

    public bool IsHeroTag => Tag?.Hero is not null;

    public string DownloadsText => Downloads is { } count ? Formats.Count(count) : "";

    public bool HasDownloads => Downloads is not null;

    public string Author { get; }

    public bool ShowsViews { get; }

    public bool HasMetric => MetricCount is > 0;

    public string Initials { get; }

    public string Detail { get; }

    public string ShortDate { get; }

    public string? Metric => IsConcealed || MetricCount is not { } value ? null
        : Localized.Format(ShowsViews ? Strings.Explore_ViewsOnGameBanana : Strings.Explore_LikesOnGameBanana, Formats.Count(value));

    public string MetricValue => IsConcealed ? "" : MetricCount is { } number ? Formats.Count(number) : Strings.Common_NotAvailable;

    public bool IsAdult => Item.Rating == ContentRating.Adult;

    public string AccessibleName
    {
        get
        {
            var parts = new List<string> { _named };
            if (!IsConcealed && Tag?.Hero is { } hero)
            {
                parts.Add(Localized.Format(Strings.Explore_HeroSkin, hero) + ".");
            }

            if (!IsConcealed && Downloads is { } downloads)
            {
                parts.Add(Localized.Format(Strings.Explore_DownloadsOnGameBanana, Formats.Count(downloads)) + ".");
            }

            if (Metric is { } metric)
            {
                parts.Add(metric + ".");
            }

            var named = string.Join(" ", parts);
            return IsInLibrary ? Localized.Format(Strings.Explore_InYourLibraryName, named) : named;
        }
    }

    public void Apply(CardFacts facts, IReadOnlyCollection<CatalogCategory> tree)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (IsConcealed)
        {
            return;
        }

        Downloads = facts.Metrics.Downloads ?? Downloads;
        MetricCount = (ShowsViews ? facts.Metrics.Views : facts.Metrics.Likes) ?? MetricCount;
        Tag = CatalogTag.Of(Item, tree, facts.Parent, facts.Category);
    }

    internal static string KindText(CatalogKind kind) => kind switch
    {
        CatalogKind.Skin => Strings.Explore_KindSkin,
        CatalogKind.Hud => Strings.Explore_KindHud,
        CatalogKind.Model => Strings.Explore_KindModel,
        CatalogKind.Animation => Strings.Explore_KindAnimation,
        CatalogKind.Gameplay => Strings.Explore_KindGameplay,
        CatalogKind.Map => Strings.Explore_KindMap,
        CatalogKind.Fixes => Strings.Explore_KindFixes,
        CatalogKind.Abilities => Strings.Explore_KindAbilities,
        CatalogKind.Events => Strings.Explore_KindEvents,
        CatalogKind.Music => Strings.Explore_KindMusic,
        CatalogKind.ItemSounds => Strings.Explore_KindItemSounds,
        CatalogKind.Killsound => Strings.Explore_KindKillsound,
        CatalogKind.StreakMusic => Strings.Explore_KindStreakMusic,
        CatalogKind.Movement => Strings.Explore_KindMovement,
        CatalogKind.SoundPack => Strings.Explore_KindSoundPack,
        CatalogKind.Voice => Strings.Explore_KindVoice,
        CatalogKind.Weapons => Strings.Explore_KindWeapons,
        _ => Strings.Explore_KindOther,
    };
}

public sealed record CardRow(IReadOnlyList<CatalogCard> Cards);

public enum ExploreLayout
{
    Cards,
    List,
}

public sealed record LayoutOption(ExploreLayout Value, string Text);

public sealed record SortOption(CatalogSort Value, string Text);

public sealed record SectionOption(CatalogSection Value, string Text);

public sealed record DateFieldOption(CatalogDateField Value, string Text);

public enum DatePresetKind
{
    Any,
    Day,
    Week,
    TwoWeeks,
    FourWeeks,
    Year,

    Between,
}

public sealed record DatePresetOption(DatePresetKind Value, string Text);

public sealed record CategoryRow(CatalogCategory Category, int Depth, string Text, bool IsIncluded, bool IsExcluded, bool HasChildren, bool IsExpanded)
{
    public Avalonia.Thickness Indent => new(Depth * 16, 0, 0, 0);

    public string IncludeName => Localized.Format(Strings.Explore_IncludeCategory, Text);

    public string ExcludeName => Localized.Format(Strings.Explore_ExcludeCategory, Text);

    public string FoldName => Localized.Format(Strings.Explore_CategoryChildren, Text, IsExpanded ? Strings.Common_Expanded : Strings.Common_Collapsed);
}

public enum ExploreChipKind
{
    Include,
    Exclude,
    Author,
    Dates,
    Adult,
}

public sealed record ExploreChip(ExploreChipKind Kind, string Text, long CategoryId)
{
    public string AccessibleName => Localized.Format(Strings.Library_RemoveTheFilter, Text);
}

public sealed record ExploreStatus(StatusKind Kind, string Text);

public sealed record AdultOption(FrogLock.Core.Settings.AdultContentPolicy Value, string Text);
