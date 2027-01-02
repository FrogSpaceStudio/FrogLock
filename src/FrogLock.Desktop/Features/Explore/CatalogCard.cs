using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CatalogCard : ObservableObject
{
    private readonly string _named;

    public CatalogCard(CatalogItem item, int index, bool concealed, RequestThumbnail? thumbnails = null,
        IReadOnlyCollection<CatalogCategory>? tree = null, GetCollectionCover? covers = null)
    {
        Item = item;
        Index = index;
        IsConcealed = concealed;
        _thumbnails = thumbnails;
        Cover = concealed ? null : CoverOf(item, thumbnails, covers);
        Thumbnail = Cover is null && !IsSound && thumbnails is not null && item.QuickImage is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card with { Blur = concealed })
            : null;
        Rating = item.Rating == ContentRating.Adult ? Strings.Explore_AdultContent : Strings.Common_Unrated;
        var updated = item.Updated ?? item.Added;
        var date = updated is { } at ? Localized.Format(Strings.Explore_UpdatedOn, Formats.LongDate(at)) : Strings.Common_DateNotAvailable;
        if (concealed)
        {
            Name = Strings.Explore_UnrevealedAdultContent;
            Initials = "";
            Detail = Strings.Explore_AsDeclaredByGameBanana;
            Author = Strings.Explore_OpenTheModPageTo;
            _named = Strings.Explore_UnrevealedAdultContentPressEnter;
            return;
        }

        Name = item.Name;
        Author = item.Author ?? Strings.Common_AuthorNotAvailable;
        Initials = Formats.Initials(item.Name);
        Downloads = item.Metrics.Downloads;
        Tag = IsWip || IsCollection ? null : CatalogTag.Of(item, tree ?? []);
        _named = Localized.Format(Strings.Explore_By, Name, item.Author ?? Strings.Explore_AuthorNotAvailable, IsWip || IsCollection ? TagText : item.Category?.Name ?? Strings.Explore_NoCategory, Rating, date);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagText), nameof(IsHeroTag), nameof(KindTag), nameof(HasTag), nameof(AccessibleName), nameof(ShortName))]
    public partial CatalogTag? Tag { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? HeroIcon { get; private set; }

    private readonly RequestThumbnail? _thumbnails;

    partial void OnTagChanged(CatalogTag? value) =>
        HeroIcon = value?.HeroIcon is { } icon && _thumbnails is not null && !IsConcealed
            ? HeroIcon?.Image == icon ? HeroIcon : new ThumbnailSource(_thumbnails, icon, ThumbnailSpec.Icon)
            : null;

    internal void AskHeroIconAgain() => HeroIcon = HeroIcon is { } known ? new(known.Request, known.Image, known.Spec) : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadsText), nameof(HasDownloads), nameof(AccessibleName))]
    public partial long? Downloads { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(StateKind), nameof(ShowsState), nameof(IsActive), nameof(ShowsDownload), nameof(AccessibleName))]
    public partial CardState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(StateKind), nameof(ShowsState), nameof(ShowsDownload), nameof(AccessibleName))]
    public partial bool IsAsked { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText), nameof(PlayName), nameof(OffersPause), nameof(OffersPlay), nameof(OffersRetry), nameof(IsSoundLoading),
        nameof(ShowsWave))]
    public partial SoundState Sound { get; internal set; }

    [ObservableProperty]
    public partial string? SoundFailure { get; internal set; }

    public bool ShowsPlay => IsSound && !IsConcealed;

    public string? SoundKeys => !ShowsPlay ? null : ShowsSwitch ? Strings.Explore_SoundKeysSwitch : Strings.Explore_SoundKeys;

    public bool ShowsWave => IsSound && Sound != SoundState.Failed;

    public bool OffersPlay => Sound is SoundState.Idle or SoundState.Paused;

    public bool OffersPause => Sound == SoundState.Playing;

    public bool OffersRetry => Sound == SoundState.Failed;

    public bool IsSoundLoading => Sound == SoundState.Loading;

    public string PlayText => Sound switch
    {
        SoundState.Loading => Strings.Explore_SoundLoading,
        SoundState.Playing => Strings.Downloads_Pause,
        SoundState.Failed => Strings.Common_Retry,
        _ => Strings.Explore_Listen,
    };

    public string PlayName => Localized.Format(Sound switch
    {
        SoundState.Loading => Strings.Explore_SoundLoadingName,
        SoundState.Playing => Strings.Explore_PauseSoundName,
        SoundState.Failed => Strings.Explore_RetrySoundName,
        _ => Strings.Explore_ListenName,
    }, Name);

    internal Guid? Operation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(ShowsProgress))]
    public partial double? DownloadFraction { get; set; }

    public string? StateText => State switch
    {
        CardState.Queued => Strings.Explore_StateQueued,
        CardState.Paused => Strings.Downloads_Paused,
        CardState.Downloading => DownloadFraction is { } fraction ? Formats.Percent(Math.Floor(fraction * 100) / 100) : Strings.Activity_Downloading,
        CardState.Waiting => Strings.Activity_Waiting,
        CardState.Checking => Strings.Explore_StateChecking,
        CardState.InLibrary => Strings.Explore_StateInLibrary,
        CardState.Active => Strings.Explore_StateActive,
        CardState.NeedsReview => Strings.Explore_StateNeedsReview,
        CardState.Failed => Strings.Common_Failed,
        CardState.Unavailable => Strings.Explore_StateUnavailable,
        _ => IsAsked ? Strings.Activity_Preparing : null,
    };

    public StatusKind StateKind => State switch
    {
        CardState.Queued or CardState.Paused or CardState.Waiting => StatusKind.Pending,
        CardState.Downloading or CardState.Checking => StatusKind.InProgress,
        CardState.InLibrary => StatusKind.Prepared,
        CardState.Active => StatusKind.Prepared,
        CardState.NeedsReview => StatusKind.ReviewRequired,
        CardState.Failed => StatusKind.Failed,
        _ => IsAsked ? StatusKind.InProgress : StatusKind.Unchecked,
    };


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSwitch), nameof(IsOff), nameof(SwitchName), nameof(SwitchAccessibleName), nameof(ShowsState), nameof(ShowsDownload),
        nameof(SoundKeys), nameof(AccessibleName))]
    public partial bool? IsOn { get; set; }

    [ObservableProperty]
    public partial bool CanSwitch { get; private set; }

    public bool ShowsSwitch => IsOn is not null && !IsConcealed;

    public bool IsOff => ShowsSwitch && IsOn == false;

    public string? SwitchName => IsOn is { } on && _switchProfile is { } profile ? Localized.Format(on ? Strings.Collection_OnIn : Strings.Collection_OffIn, profile) : null;

    public string? SwitchAccessibleName => SwitchName is { } state ? $"{Name}. {state}." : null;

    public event Action<CatalogCard, bool>? Switched;

    private string? _switchProfile;

    private bool _isShowingSwitch;

    partial void OnIsOnChanged(bool? value)
    {
        if (!_isShowingSwitch && value is { } on)
        {
            Switched?.Invoke(this, on);
        }
    }

    internal void ShowSwitch(bool? on, bool can, string? profile)
    {
        CanSwitch = can;
        if (_switchProfile != profile)
        {
            _switchProfile = profile;
            OnPropertyChanged(nameof(SwitchName));
            OnPropertyChanged(nameof(SwitchAccessibleName));
            OnPropertyChanged(nameof(AccessibleName));
        }

        Put(on);
    }

    internal void Revert(bool on) => Put(on);

    private void Put(bool? on)
    {
        _isShowingSwitch = true;
        IsOn = on;
        _isShowingSwitch = false;
    }

    public bool ShowsState => !IsConcealed && (State != CardState.None || IsAsked) && !ShowsSwitch;

    public bool IsActive => State == CardState.Active;

    public bool ShowsProgress => !IsConcealed && DownloadFraction is not null;

    public string Rating { get; }

    public CatalogItem Item { get; }

    public int Index { get; }

    public bool IsConcealed { get; }

    public ThumbnailSource? Thumbnail { get; }

    public string Name { get; }

    public string? TagText => IsConcealed ? null
        : IsCollection ? Strings.Explore_CollectionTag
        : IsWip ? StageText(Item.Work?.Stage ?? WorkStage.Unknown)
        : Tag is null ? null : Tag.Hero ?? KindText(Tag.Kind);

    public bool HasTag => TagText is not null;

    public bool IsCollection => Item.Id.Section == CatalogSection.Collection;

    public bool IsWip => Item.Id.Section == CatalogSection.Wip;

    public bool IsSound => Item.Id.Section == CatalogSection.Sound;

    public CoverSource? Cover { get; }

    public bool HasMedia => Thumbnail is not null || Cover is not null;

    public bool ShowsFigures => !IsConcealed && !IsWip && !IsCollection;

    public string? ProgressText => !IsConcealed && Item.Work?.Percent is { } percent ? Formats.Percent(percent / 100d) : null;

    public string? AsideText => ProgressText ?? ItemCountText;

    public string? ItemCountText => IsConcealed || Item.ItemCount is not { } count ? null
        : count == 1 ? Strings.Explore_ItemCountOne
        : Localized.Format(Strings.Explore_ItemCount, Formats.Count(count));

    public string ByLine => IsConcealed || Item.Author is null ? Author : Localized.Format(Strings.Common_ByAuthor, Item.Author);

    public bool ShowsDownload => !IsConcealed && State == CardState.None && !IsAsked && !IsWip && !IsCollection && !ShowsSwitch;

    public bool IsHeroTag => Tag?.Hero is not null;

    public CatalogTag? KindTag => IsWip || IsCollection ? null : Tag;

    public string DownloadsText => Downloads is { } count ? Formats.Count(count) : "";

    public bool HasDownloads => ShowsFigures && Downloads is not null;

    public string Detail { get; } = "";

    public string Author { get; }

    public string Initials { get; }

    public string DownloadName => Localized.Format(Strings.Explore_DownloadName, Name);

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

            if (HasDownloads && Downloads is { } downloads)
            {
                parts.Add(Localized.Format(Strings.Explore_DownloadsOnGameBanana, Formats.Count(downloads)) + ".");
            }

            if (ProgressText is { } progress)
            {
                parts.Add(Localized.Format(Strings.Explore_WipProgressName, progress));
            }

            if (ItemCountText is { } items)
            {
                parts.Add(items + ".");
            }

            if (ShowsSwitch)
            {
                parts.Add(SwitchName + ".");
            }
            else if (StateText is { } state)
            {
                parts.Add((State == CardState.Downloading ? Strings.Activity_Downloading : state) + ".");
            }

            return string.Join(" ", parts);
        }
    }

    public string ShortName => $"{Name}. {(Tag?.Hero is { } hero ? Localized.Format(Strings.Explore_HeroSkin, hero) : TagText)}.";

    public void Apply(CardFacts facts, IReadOnlyCollection<CatalogCategory> tree)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (IsConcealed)
        {
            return;
        }

        Downloads = facts.Metrics.Downloads ?? Downloads;
        var item = Item.Root is null && facts is { Root: { } root, Category: { } leaf } && leaf.Id != root.Id
            ? Item with { Root = root, Category = leaf }
            : Item;
        Tag = CatalogTag.Of(item, tree, facts.Parent, facts.Category);
    }

    public bool LacksHero => Tag is { Kind: CatalogKind.Skin, Hero: null } && Item.Root is not null;

    public void Learn(IReadOnlyCollection<CatalogCategory> tree)
    {
        if (LacksHero)
        {
            Tag = CatalogTag.Of(Item, tree);
        }
    }

    public static CoverSource? CoverOf(CatalogItem collection, RequestThumbnail? thumbnails, GetCollectionCover? covers)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return collection.Id.Section == CatalogSection.Collection && thumbnails is not null && covers is not null
            ? new CoverSource(cancellationToken => TilesAsync(collection, thumbnails, covers, cancellationToken))
            : null;
    }

    private static string StageText(WorkStage stage) => stage switch
    {
        WorkStage.InDevelopment => Strings.Explore_WipInDevelopment,
        WorkStage.OnHold => Strings.Explore_WipOnHold,
        WorkStage.Completed => Strings.Explore_WipCompleted,
        _ => Strings.Explore_WipOne,
    };

    private static async Task<IReadOnlyList<ThumbnailSource>?> TilesAsync(CatalogItem collection, RequestThumbnail thumbnails, GetCollectionCover covers,
        CancellationToken cancellationToken)
    {
        if (thumbnails.Blocked() is not null)
        {
            return null;
        }

        try
        {
            var images = await covers.ExecuteAsync(collection, cancellationToken);
            return [.. images.Select((image, at) => new ThumbnailSource(thumbnails,
                at > 0 ? image.SmallImage : image.QuickImage, ThumbnailSpec.Card))];
        }
        catch (CatalogUnavailableException)
        {
            return null;
        }
    }

    internal static string CategoryText(CatalogCategory root) => Enum.GetValues<CatalogKind>().FirstOrDefault(kind => CatalogTag.IsRoot(root, kind), (CatalogKind)(-1)) switch
    {
        (CatalogKind)(-1) => root.Name,
        CatalogKind.Skin => Strings.Explore_TypeSkins,
        CatalogKind.Fixes => Strings.Explore_TypeFixes,
        CatalogKind.Animation => Strings.Explore_TypeAnimations,
        CatalogKind.Model => Strings.Explore_TypeModels,
        CatalogKind.Map => Strings.Explore_TypeMaps,
        CatalogKind.Other => Strings.Explore_TypeOther,
        var kind => KindText(kind),
    };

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

public sealed record SectionOption(CatalogSection Value, string Text);

public sealed record ExploreStatus(StatusKind Kind, string Text);
