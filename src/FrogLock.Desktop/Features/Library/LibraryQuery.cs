using System.Globalization;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public enum StatusFilter
{
    All,
    Chosen,
    NotChosen,
    Pending,

    HasUpdate,
    NeedsAttention,
}

public enum EntryOrigin
{
    Local,
    GameBanana,
}

public enum OriginFilter
{
    All,
    Local,
    GameBanana,
}

public enum SortColumn
{
    Library,
    Chosen,
    Name,
    Status,
    Size,
}

public enum ChipKind
{
    Search,
    Status,
    Origin,
    Hero,
}

public sealed record StatusChoice(StatusFilter Value, string Text);

public sealed record OriginChoice(OriginFilter Value, string Text);

public sealed record HeroChoice(string? Value, string Text);

public sealed record FilterChip(ChipKind Kind, string Text)
{
    public string AccessibleName => Localized.Format(Strings.Library_RemoveTheFilter, Text);
}

public sealed record ColumnHeader(SortColumn Column, string Text, bool IsSorted, bool Descending)
{
    public bool IsAscending => IsSorted && !Descending;

    public bool IsDescending => IsSorted && Descending;

    public string AccessibleName => !IsSorted ? Localized.Format(Strings.Library_NotSortedPressToSort, Text)
        : Descending ? Localized.Format(Strings.Library_SortedDescendingPressToReturn, Text)
        : Localized.Format(Strings.Library_SortedAscendingPressToSort, Text);
}

public sealed record LibraryQuery(string Search, StatusFilter Status, OriginFilter Origin, SortColumn Column, bool Descending)
{
    public static LibraryQuery Default { get; } = new("", StatusFilter.All, OriginFilter.All, SortColumn.Library, false);

    public string? Hero { get; init; }

    public static IReadOnlyList<StatusChoice> StatusOptions =>
    [
        new(StatusFilter.All, Strings.Common_All),
        new(StatusFilter.Chosen, Strings.Library_Chosen2),
        new(StatusFilter.NotChosen, Strings.Library_NotChosen),
        new(StatusFilter.Pending, Strings.Library_WithUnappliedChanges),
        new(StatusFilter.HasUpdate, Strings.Library_WithUpdate),
        new(StatusFilter.NeedsAttention, Strings.Library_NeedAttention),
    ];

    public static IReadOnlyList<OriginChoice> OriginOptions =>
    [
        new(OriginFilter.All, Strings.Common_All),
        new(OriginFilter.Local, Strings.Library_Local),
        new(OriginFilter.GameBanana, "GameBanana"),
    ];

    public bool IsFiltered => Search.Trim().Length > 0 || Status != StatusFilter.All || Hero is not null || Origin != OriginFilter.All;

    public IReadOnlyList<FilterChip> Chips
    {
        get
        {
            var chips = new List<FilterChip>();
            if (Search.Trim() is { Length: > 0 } term)
            {
                chips.Add(new FilterChip(ChipKind.Search, Localized.Format(Strings.Library_Search, term)));
            }

            if (Status != StatusFilter.All)
            {
                chips.Add(new FilterChip(ChipKind.Status, Localized.Format(Strings.Library_Status, StatusOptions.Single(option => option.Value == Status).Text)));
            }

            if (Hero is { } hero)
            {
                chips.Add(new FilterChip(ChipKind.Hero, Localized.Format(Strings.Library_HeroChip, hero)));
            }

            if (Origin != OriginFilter.All)
            {
                chips.Add(new FilterChip(ChipKind.Origin, Localized.Format(Strings.Library_Origin, OriginOptions.Single(option => option.Value == Origin).Text)));
            }

            return chips;
        }
    }

    public LibraryQuery Without(ChipKind kind) => kind switch
    {
        ChipKind.Search => this with { Search = "" },
        ChipKind.Status => this with { Status = StatusFilter.All },
        ChipKind.Hero => this with { Hero = null },
        _ => this with { Origin = OriginFilter.All },
    };

    public LibraryQuery WithoutFilters() => this with { Search = "", Status = StatusFilter.All, Hero = null, Origin = OriginFilter.All };

    public LibraryQuery SortedBy(SortColumn column) =>
        Column != column ? this with { Column = column, Descending = false }
        : !Descending ? this with { Descending = true }
        : this with { Column = SortColumn.Library, Descending = false };

    public ColumnHeader HeaderOf(SortColumn column, string text) => new(column, text, Column == column, Descending);

    public List<LibraryRow> Apply(IEnumerable<LibraryRow> inLibraryOrder)
    {
        var term = Search.Trim();
        var matching = inLibraryOrder.Where(row => Matches(row, term));
        return Column switch
        {
            SortColumn.Chosen => Sort(matching, row => row.ChosenAt is { } at ? ((int)at.Layer, at.Position) : (int.MaxValue, 0), Comparer<(int, int)>.Default),
            SortColumn.Name => Sort(matching, row => row.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true)),
            SortColumn.Status => Sort(matching, row => Urgency(row.Status), Comparer<int>.Default),
            SortColumn.Size => Sort(matching, row => row.Bytes, Comparer<long>.Default),
            _ => [.. matching],
        };
    }

    private bool Matches(LibraryRow row, string term) =>
        (term.Length == 0 || row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase))
        && Status switch
        {
            StatusFilter.Chosen => row.IsChosen,
            StatusFilter.NotChosen => !row.IsChosen,
            StatusFilter.Pending => row.Status == StatusKind.Pending,
            StatusFilter.HasUpdate => row.HasUpdate,
            StatusFilter.NeedsAttention => row.CannotChoose == ChoiceBlock.ReviewRequired
                || row.Observed is DiskObservation.ChangedOutside or DiskObservation.MissingFromGame,
            _ => true,
        }
        && (Hero is null || string.Equals(row.Hero, Hero, StringComparison.Ordinal))
        && Origin switch
        {
            OriginFilter.Local => row.Origin == EntryOrigin.Local,
            OriginFilter.GameBanana => row.Origin == EntryOrigin.GameBanana,
            _ => true,
        };

    private List<LibraryRow> Sort<TKey>(IEnumerable<LibraryRow> rows, Func<LibraryRow, TKey> key, IComparer<TKey> comparer) =>
        [.. Descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer)];

    private static int Urgency(StatusKind kind) => kind switch
    {
        StatusKind.MissingFromGame => 0,
        StatusKind.ChangedOutside => 1,
        StatusKind.Pending => 2,
        StatusKind.ReviewRequired => 3,
        StatusKind.AwaitingSelection => 4,
        StatusKind.Failed => 5,
        StatusKind.UpdateAvailable => 6,
        StatusKind.Applied => 7,
        StatusKind.Unmounted => 8,
        StatusKind.Prepared => 9,
        _ => 10,
    };
}
