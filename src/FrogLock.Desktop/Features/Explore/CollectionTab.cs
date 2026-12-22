using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Explore;

public enum CollectionShow
{
    All,

    NotDownloaded,
    InMyMods,

    Unavailable,
}

public sealed partial class CollectionTab(CollectionShow value) : ObservableObject
{
    public CollectionShow Value => value;

    public string Text => Value switch
    {
        CollectionShow.NotDownloaded => Strings.Collection_NotDownloaded,
        CollectionShow.InMyMods => Strings.Explore_StateInLibrary,
        CollectionShow.Unavailable => Strings.Collection_NotAvailable,
        _ => Strings.Common_All,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(AccessibleName))]
    public partial int? Count { get; internal set; }

    public string? CountText => Count is { } count ? Formats.Count(count) : null;

    public string AccessibleName => CountText is { } count ? $"{Text} {count}" : Text;

    public bool Has(CardState place) => Value switch
    {
        CollectionShow.All => true,
        CollectionShow.InMyMods => place is CardState.InLibrary or CardState.Active or CardState.NeedsReview,
        CollectionShow.Unavailable => place == CardState.Unavailable,
        _ => place is CardState.None or CardState.Queued or CardState.Paused or CardState.Downloading or CardState.Waiting or CardState.Checking or CardState.Failed,
    };
}

public sealed record CollectionFigure(string Value, string Label, bool IsWarning = false);
