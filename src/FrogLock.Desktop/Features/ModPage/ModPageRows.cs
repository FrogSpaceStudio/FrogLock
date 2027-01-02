using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.ModPage;

public enum ModPagePhase
{
    None,
    Loading,
    Ready,
    Failed,
}

public sealed record ModPageSeed(ProviderItemId? Item)
{
    public string? Name { get; init; }

    public string? Author { get; init; }

    public string? Tag { get; init; }

    public Uri? HeroIcon { get; init; }

    public ThumbnailSource? Cover { get; init; }

    public string Initials { get; init; } = "";

    public bool IsSound { get; init; }
}

public enum ContentTabKind
{
    Description,
    Files,
    Credits,
    Changelog,
    License,
}

public sealed partial class ContentTab(ContentTabKind kind, string text) : ObservableObject
{
    public ContentTabKind Kind { get; } = kind;

    public string Text { get; } = text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount), nameof(AccessibleName))]
    public partial string? Count { get; set; }

    public bool HasCount => Count is not null;

    public string AccessibleName => Count is { } count ? Localized.Format(Strings.ModPage_TabWithCount, Text, count) : Text;
}

public sealed record HashRow(string Name, string Md5);

public enum ChangeTone
{
    Neutral,
    Added,
    Improved,
    Fixed,
    Removed,
}

public sealed record AuthorRow(string Name, string Role, ThumbnailSource? Avatar)
{
    public string Initials => Formats.Initials(Name) is { Length: > 0 } initials ? initials : "?";
}

public sealed record ChangeRow(string Kind, string Text, ChangeTone Tone = ChangeTone.Neutral)
{
    public bool HasKind => Kind.Length > 0;

    public bool IsAdded => Tone == ChangeTone.Added;

    public bool IsImproved => Tone == ChangeTone.Improved;

    public bool IsFixed => Tone == ChangeTone.Fixed;

    public bool IsRemoved => Tone == ChangeTone.Removed;
}

public sealed record UpdateRow(string? Version, string Date, string Title, IReadOnlyList<ChangeRow> Changes)
{
    public bool HasVersion => Version is not null;

    public bool HasTitle => Title.Length > 0;
}

public sealed record GalleryImage(int Index, ThumbnailSource? Thumbnail, string Name, YouTubeVideo? Video = null)
{
    public bool IsVideo => Video is not null;
}
