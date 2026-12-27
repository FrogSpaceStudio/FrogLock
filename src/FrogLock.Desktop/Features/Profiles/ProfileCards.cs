using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Profiles;

public sealed record ProfileTile(ThumbnailSource? Image, string Initials);

public sealed partial class ProfileItem(Profile profile) : ObservableObject
{
    public const int TileCount = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Spoken))]
    public partial Profile Profile { get; set; } = profile;

    public string Name => Profile.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Context { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTag), nameof(IsPending), nameof(IsSettled))]
    public partial StatusKind Kind { get; set; } = StatusKind.Prepared;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Tag { get; set; } = "";

    public bool HasTag => Kind != StatusKind.Prepared;

    public bool IsPending => Kind == StatusKind.Pending;

    public bool IsSettled => HasTag && !IsPending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TileColumns), nameof(TileRows))]
    public partial IReadOnlyList<ProfileTile> Tiles { get; set; } = [];

    public int TileColumns => Tiles.Count > 1 ? 2 : 1;

    public int TileRows => Tiles.Count > 2 ? 2 : 1;

    public string Spoken => $"{Name}. {Tag}. {Context}";
}

public sealed partial class ProfileMod(LibraryEntry entry) : ObservableObject
{
    private bool _updating;

    public Guid EntryId { get; } = entry.Id;

    public string Name { get; } = entry.Name;

    public InstalledRelease? Release { get; } = entry.Release;

    public long Bytes { get; } = entry.Sets.Sum(set => set.Size);

    public bool IsSound { get; } = entry.Release?.Item.Section == CatalogSection.Sound;

    public string Initials => Formats.Initials(Name);

    [ObservableProperty]
    public partial ThumbnailSource? Thumbnail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag))]
    public partial string? Hero { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? Head { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag))]
    public partial CatalogKind? Kind { get; private set; }

    public string? Tag => Hero ?? (Kind is { } kind ? CatalogCard.KindText(kind) : Release is null ? Strings.Library_LocalFile : null);

    public bool IsUnsure => Release is not null && (Kind is null || (Kind == CatalogKind.Skin && Hero is null));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSwitch), nameof(NeedsDecision), nameof(DecisionText))]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSwitch), nameof(NeedsDecision), nameof(DecisionText))]
    public partial ChoiceBlock? Block { get; private set; }

    public bool CanSwitch => IsOn || Block is null;

    public bool NeedsDecision => Block == ChoiceBlock.ReviewRequired || (!IsOn && Block == ChoiceBlock.WaitingForSelection);

    public string DecisionText => Block == ChoiceBlock.WaitingForSelection ? Strings.Library_ChooseWhichFile : Strings.Common_Review;

    internal bool IsOf(LibraryEntry current) => Release?.InstalledAt == current.Release?.InstalledAt && Name == current.Name && Bytes == current.Sets.Sum(set => set.Size);

    public event Action<ProfileMod, bool>? Switched;

    internal void Identify(string? hero, CatalogKind? kind, ThumbnailSource? head)
    {
        Hero = hero;
        Kind = kind;
        Head = Head?.Image == head?.Image ? Head : head;
    }

    internal void Show(bool on, ChoiceBlock? block)
    {
        _updating = true;
        IsOn = on;
        Block = block;
        _updating = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_updating)
        {
            Switched?.Invoke(this, value);
        }
    }
}
