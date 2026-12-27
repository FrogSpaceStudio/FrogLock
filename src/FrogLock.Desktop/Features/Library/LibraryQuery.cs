using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public enum StatusFilter
{
    All,
    Chosen,
    NotChosen,

    NeedsAttention,

    Conflicts,
}

public enum EntryOrigin
{
    Local,
    GameBanana,
}

public sealed record ViewChoice(bool IsList, string Text);

public sealed partial class StatusTab(StatusFilter value) : ObservableObject
{
    public StatusFilter Value => value;

    public string Text => Value switch
    {
        StatusFilter.Chosen => Strings.Library_Chosen2,
        StatusFilter.NotChosen => Strings.Library_NotChosen,
        StatusFilter.NeedsAttention => Strings.Library_WithNotices,
        StatusFilter.Conflicts => Strings.Library_Conflicts,
        _ => Strings.Common_All,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial int Count { get; set; }

    public string CountText => Count.ToString(CultureInfo.CurrentCulture);
}

public sealed record LibraryQuery(string Search, StatusFilter Status, BarSort Sort)
{
    public static LibraryQuery Default { get; } = new("", StatusFilter.All, BarSort.Default);

    public IReadOnlyCollection<string> Heroes { get; init; } = [];

    public IReadOnlyCollection<string> Kinds { get; init; } = [];

    public bool Excludes { get; init; }

    public NsfwFilter Nsfw { get; init; } = NsfwFilter.Show;

    public bool HideOutdated { get; init; }

    public DateTimeOffset? AddedSince { get; init; }

    public DateTimeOffset? UpdatedSince { get; init; }

    public static string KindText(string key) =>
        key == LibraryRow.LocalKind ? Strings.Library_LocalFile
        : Enum.TryParse<CatalogKind>(key, out var kind) ? CatalogCard.KindText(kind)
        : key;

    public bool HasBarFilters => Heroes.Count > 0 || Kinds.Count > 0 || Nsfw != NsfwFilter.Show || HideOutdated
        || AddedSince is not null || UpdatedSince is not null;

    public bool IsFiltered => Search.Trim().Length > 0 || Status != StatusFilter.All || HasBarFilters;

    public int CountIn(StatusFilter status, IEnumerable<LibraryRow> rows)
    {
        var term = Search.Trim();
        var probe = this with { Status = status };
        return rows.Count(row => probe.Matches(row, term, row.IsChosen));
    }

    public List<LibraryRow> Apply(IEnumerable<LibraryRow> inLibraryOrder, IReadOnlyDictionary<Guid, (bool Chosen, Placement? At)>? frozen = null, bool sortsNow = false,
        LibraryRow? open = null)
    {
        var term = Search.Trim();
        (bool Chosen, Placement? At) Facts(LibraryRow row) => frozen is not null && frozen.TryGetValue(row.EntryId, out var known) ? known : (row.IsChosen, row.ChosenAt);
        var matching = inLibraryOrder.Where(row => row == open || Matches(row, term, Facts(row).Chosen)).ToList();
        return Sort switch
        {
            BarSort.Newest => [.. Enumerable.Reverse(matching)],
            BarSort.Name => [.. matching.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)],
            BarSort.Updated => [.. matching.OrderByDescending(row => row.ChangedAt)],
            _ => [.. matching.OrderBy(row => (sortsNow ? (row.IsChosen, row.ChosenAt) : Facts(row)) is (true, { } at) ? ((int)at.Layer, at.Position) : (int.MaxValue, 0))],
        };
    }

    public bool Finds(LibraryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (this with { Status = StatusFilter.All }).Matches(row, Search.Trim(), row.IsChosen);
    }

    internal static bool NeedsAttention(LibraryRow row) =>
        row.CannotChoose is ChoiceBlock.ReviewRequired or ChoiceBlock.WaitingForSelection
        || row.HasUpdate
        || row.Observed is DiskObservation.ChangedOutside or DiskObservation.MissingFromGame;

    private bool Matches(LibraryRow row, string term, bool chosen) =>
        (term.Length == 0
            || row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || row.Author?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true)
        && Status switch
        {
            StatusFilter.Chosen => chosen,
            StatusFilter.NotChosen => !chosen,
            StatusFilter.NeedsAttention => NeedsAttention(row),
            StatusFilter.Conflicts => chosen && row.HasConflict,
            _ => true,
        }
        && MatchesChosen(row)
        && Nsfw switch
        {
            NsfwFilter.Hide => row.Published?.Rating != ContentRating.Adult,
            NsfwFilter.Only => row.Published?.Rating == ContentRating.Adult,
            _ => true,
        }
        && !(HideOutdated && row.Published?.IsObsolete == true)
        && (AddedSince is not { } added || row.Published?.Added >= added)
        && (UpdatedSince is not { } updated || row.Published?.Updated >= updated);

    private bool MatchesChosen(LibraryRow row)
    {
        if (Heroes.Count == 0 && Kinds.Count == 0)
        {
            return true;
        }

        var byHero = row.Hero is { } hero && Heroes.Contains(hero);
        var byKind = row.KindKey is { } kind && Kinds.Contains(kind) && (Excludes || Heroes.Count == 0 || kind != nameof(CatalogKind.Skin));
        return (byHero || byKind) != Excludes;
    }
}
