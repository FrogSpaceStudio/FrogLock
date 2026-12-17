namespace FrogLock.Core.Catalog;

public enum CatalogSort
{
    Newest,
    MostDownloaded,

    Updated,

    Relevance,
}

public sealed record CatalogQuery
{
    public const int PageSize = 24;

    public const int MaxTextLength = 100;

    public CatalogQuery(CatalogSection section, string text, CatalogSort sort, int page, CatalogFilters? filters = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        Section = section;
        Text = ProviderText.Line(text, MaxTextLength);
        Sort = sort;
        Page = page;
        Filters = filters ?? CatalogFilters.None;
    }

    public CatalogSection Section { get; }

    public string Text { get; }

    public CatalogSort Sort { get; }

    public int Page { get; }

    public CatalogFilters Filters { get; }

    public long? RemoteCategory => Filters.IsRemote && Filters.Include.Count == 1 ? Filters.Include[0] : null;

    public CatalogQuery WithPage(int page) => new(Section, Text, Sort, page, Filters);
}

public enum CatalogDateField
{
    Added,
    Updated,
}

public sealed record CatalogDateFilter(CatalogDateField Field, DateTimeOffset? From, DateTimeOffset? To)
{
    public bool Contains(DateTimeOffset? date) =>
        date is { } at && (From is not { } from || at >= from) && (To is not { } to || at < to);

    public static CatalogDateFilter Days(CatalogDateField field, DateOnly? from, DateOnly? to, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (from is null && to is null)
        {
            throw new ArgumentException("Un intervalo necesita al menos un lado.", nameof(from));
        }

        if (from > to)
        {
            throw new ArgumentException("El primer día es posterior al último.", nameof(from));
        }

        return new(field, from is { } first ? StartOf(first, zone) : null, to is { } last ? StartOf(last.AddDays(1), zone) : null);
    }

    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var offset = zone.IsAmbiguousTime(midnight) ? zone.GetAmbiguousTimeOffsets(midnight).Max() : zone.GetUtcOffset(midnight);
        return new DateTimeOffset(midnight, offset).ToUniversalTime();
    }
}

public sealed class CatalogFilters : IEquatable<CatalogFilters>
{
    public static CatalogFilters None { get; } = new();

    public CatalogFilters(IEnumerable<long>? include = null, IEnumerable<long>? exclude = null, string? author = null, CatalogDateFilter? dates = null)
    {
        Include = Normalize(include);
        Exclude = Normalize(exclude);
        Author = ProviderText.Line(author);
        Dates = dates;
    }

    public IReadOnlyList<long> Include { get; }

    public IReadOnlyList<long> Exclude { get; }

    public string Author { get; }

    public CatalogDateFilter? Dates { get; }

    public bool IsEmpty => Include.Count == 0 && Exclude.Count == 0 && Author.Length == 0 && Dates is null;

    public bool IsRemote => Include.Count <= 1 && Exclude.Count == 0 && Author.Length == 0 && Dates is null;

    public CatalogFilters With(IEnumerable<long>? include = null, IEnumerable<long>? exclude = null) =>
        new(include ?? Include, exclude ?? Exclude, Author, Dates);

    public bool Equals(CatalogFilters? other) => other is not null
        && Include.SequenceEqual(other.Include) && Exclude.SequenceEqual(other.Exclude)
        && string.Equals(Author, other.Author, StringComparison.Ordinal) && Equals(Dates, other.Dates);

    public override bool Equals(object? obj) => Equals(obj as CatalogFilters);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var id in Include)
        {
            hash.Add(id);
        }

        hash.Add(-1);
        foreach (var id in Exclude)
        {
            hash.Add(id);
        }

        hash.Add(Author, StringComparer.Ordinal);
        hash.Add(Dates);
        return hash.ToHashCode();
    }

    private static long[] Normalize(IEnumerable<long>? ids) => ids is null ? [] : [.. ids.Where(id => id > 0).Distinct().Order()];
}

public sealed record CatalogPage(CatalogQuery Query, IReadOnlyList<CatalogItem> Items, int TotalCount, bool IsLastPage, CatalogFreshness Freshness)
{
    public int PageCount => Math.Max(Query.Page, (TotalCount + CatalogQuery.PageSize - 1) / CatalogQuery.PageSize);

    public int Discarded { get; init; }
}

public sealed record CatalogFreshness(DateTimeOffset SavedAt, CatalogFailure? Fallback = null)
{
    public bool IsFallback => Fallback is not null;

    public bool NotSaved { get; init; }

    public bool Revalidating { get; init; }
}
