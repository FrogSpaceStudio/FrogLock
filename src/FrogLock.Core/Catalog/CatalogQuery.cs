namespace FrogLock.Core.Catalog;

public enum CatalogSort
{
    Newest,
    MostDownloaded,

    Updated,

    Relevance,

    Trending,

    MostLiked,

    Recommended,
}

public sealed class OwnedItems : IEquatable<OwnedItems>
{
    private readonly long[] _ids;
    private readonly HashSet<long> _known;

    public OwnedItems(IEnumerable<long> ids)
    {
        _ids = [.. ids.Distinct().Order()];
        _known = [.. _ids];
    }

    public static OwnedItems None { get; } = new([]);

    public bool Contains(long id) => _known.Contains(id);

    public bool Equals(OwnedItems? other) => other is not null && _ids.AsSpan().SequenceEqual(other._ids);

    public override bool Equals(object? obj) => Equals(obj as OwnedItems);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var id in _ids)
        {
            hash.Add(id);
        }

        return hash.ToHashCode();
    }
}

public sealed record CatalogQuery
{
    public const int PageSize = 24;

    public const int MaxTextLength = 100;

    public CatalogQuery(CatalogSection section, string text, CatalogSort sort, int page, CatalogFilters? filters = null, long? collection = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        if (collection is not null && section != CatalogSection.Collection)
        {
            throw new ArgumentException("Solo se abre una colección en su sección.", nameof(collection));
        }

        Collection = collection;
        Section = section;
        Text = ProviderText.Line(text, MaxTextLength);
        Sort = sort;
        Page = page;
        Filters = filters ?? CatalogFilters.None;
    }

    public CatalogSection Section { get; }

    public string Text { get; }

    public CatalogSort Sort { get; }

    public int Page { get; private init; }

    public int PerPage { get; init; } = PageSize;

    public long? Submitter { get; init; }

    public CatalogFilters Filters { get; }

    public OwnedItems Owned { get; init; } = OwnedItems.None;

    public long? RemoteCategory => Filters.IsRemote && Filters.Include.Count == 1 ? Filters.Include[0] : null;

    public long? Collection { get; }

    public CatalogQuery WithPage(int page)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        return this with { Page = page };
    }
}

public sealed class CatalogFilters : IEquatable<CatalogFilters>
{
    public static CatalogFilters None { get; } = new();

    public CatalogFilters(IEnumerable<long>? include = null, IEnumerable<long>? exclude = null, string? author = null, bool adultOnly = false, bool hideObsolete = false,
        DateTimeOffset? addedSince = null, DateTimeOffset? updatedSince = null, int? minItems = null, int? maxItems = null)
    {
        Include = Normalize(include);
        Exclude = Normalize(exclude);
        Author = ProviderText.Line(author);
        AdultOnly = adultOnly;
        HideObsolete = hideObsolete;
        AddedSince = addedSince;
        UpdatedSince = updatedSince;
        MinItems = minItems;
        MaxItems = maxItems;
    }

    public IReadOnlyList<long> Include { get; }

    public IReadOnlyList<long> Exclude { get; }

    public string Author { get; }

    public bool AdultOnly { get; }

    public bool HideObsolete { get; }

    public DateTimeOffset? AddedSince { get; }

    public DateTimeOffset? UpdatedSince { get; }

    public int? MinItems { get; }

    public int? MaxItems { get; }

    public bool IsEmpty => Include.Count == 0 && IsRemote;

    public bool IsRemote => Include.Count <= 1 && Exclude.Count == 0 && Author.Length == 0 && !AdultOnly && !HideObsolete
        && AddedSince is null && UpdatedSince is null && MinItems is null && MaxItems is null;

    public CatalogFilters With(IEnumerable<long>? include = null, IEnumerable<long>? exclude = null) =>
        new(include ?? Include, exclude ?? Exclude, Author, AdultOnly, HideObsolete, AddedSince, UpdatedSince, MinItems, MaxItems);

    public bool Equals(CatalogFilters? other) => other is not null
        && Include.SequenceEqual(other.Include) && Exclude.SequenceEqual(other.Exclude)
        && string.Equals(Author, other.Author, StringComparison.Ordinal)
        && AdultOnly == other.AdultOnly && HideObsolete == other.HideObsolete
        && AddedSince == other.AddedSince && UpdatedSince == other.UpdatedSince
        && MinItems == other.MinItems && MaxItems == other.MaxItems;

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
        hash.Add(AdultOnly);
        hash.Add(HideObsolete);
        hash.Add(AddedSince);
        hash.Add(UpdatedSince);
        hash.Add(MinItems);
        hash.Add(MaxItems);
        return hash.ToHashCode();
    }

    private static long[] Normalize(IEnumerable<long>? ids) => ids is null ? [] : [.. ids.Where(id => id > 0).Distinct().Order()];
}

public sealed record CatalogPage(CatalogQuery Query, IReadOnlyList<CatalogItem> Items, int TotalCount, bool IsLastPage, CatalogFreshness Freshness)
{
    public int PageSize { get; init; } = CatalogQuery.PageSize;

    public int PageCount => Math.Max(Query.Page, (TotalCount + PageSize - 1) / PageSize);

    public int Omitted { get; init; }

    public int Discarded { get; init; }
}

public sealed record CatalogFreshness(DateTimeOffset SavedAt, CatalogFailure? Fallback = null)
{
    public bool IsFallback => Fallback is not null;

    public bool NotSaved { get; init; }

    public bool Revalidating { get; init; }
}
