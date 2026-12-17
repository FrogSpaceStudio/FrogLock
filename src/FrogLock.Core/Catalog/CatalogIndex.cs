using System.Text;
using FrogLock.Core.Settings;

namespace FrogLock.Core.Catalog;

public sealed record LocalSearchResult(IReadOnlyList<CatalogItem> Visible, int Total, int HiddenAdult, IReadOnlyList<SpellingCorrection> Corrections);

public sealed record SpellingCorrection(string Typed, string Suggested);

public sealed class CatalogIndex
{
    private const byte Approximate = 3;
    private const byte Substring = 4;
    private const byte Prefix = 7;
    private const byte Exact = 10;
    private const int TitleWeight = 3;
    private const int CategoryWeight = 2;
    private const int AuthorWeight = 1;
    private const int TitleEqualsBonus = 40;
    private const int TitleStartsBonus = 20;
    private const int MinSubstring = 3;
    private const int MinApproximate = 4;
    private const int MaxVariants = 3;
    private const int MaxApproximateWords = 2;
    private const int MaxDepth = 16;
    private const int CancellationStride = 1024;
    private const int NoAuthor = -1;

    private static readonly CategoryPath _noPath = new([], []);

    private readonly string[] _vocabulary;

    private readonly int[] _frequency;

    private readonly Document[] _documents;

    private readonly Dictionary<string, int> _authors;

    private readonly string[] _authorNames;

    private readonly int[][] _orders;

    private readonly int[][] _ranks;

    private CatalogIndex(CatalogSection section, IReadOnlyList<CatalogCategory> categories, string[] vocabulary, int[] frequency,
        Document[] documents, Dictionary<string, int> authors, string[] authorNames)
    {
        Section = section;
        Categories = categories;
        _vocabulary = vocabulary;
        _frequency = frequency;
        _documents = documents;
        _authors = authors;
        _authorNames = authorNames;
        _orders = [.. Enum.GetValues<Order>().Select(order => Sorted(documents, order))];
        _ranks = [.. _orders.Select(positions =>
        {
            var ranks = new int[positions.Length];
            for (var at = 0; at < positions.Length; at++)
            {
                ranks[positions[at]] = at;
            }

            return ranks;
        })];
    }

    private enum Order
    {
        Ties,
        Newest,
        Updated,
        Downloads,
    }

    public CatalogSection Section { get; }

    public int Count => _documents.Length;

    public IReadOnlyList<CatalogCategory> Categories { get; }

    public static CatalogIndex Build(CatalogSection section, IReadOnlyList<CatalogItem> items, IReadOnlyList<CatalogCategory> categories,
        CatalogIndex? previous = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(categories);
        var (tree, byId) = Merge(categories, items);
        Dictionary<long, int>? reusable = null;
        if (previous is not null && previous.Section == section)
        {
            reusable = new Dictionary<long, int>(previous._documents.Length);
            for (var at = 0; at < previous._documents.Length; at++)
            {
                reusable[previous._documents[at].Item.Id.Id] = at;
            }
        }

        var words = new HashSet<string>(StringComparer.Ordinal);
        var paths = new Dictionary<long, (long[] Ids, List<string> Words)>();
        var pending = new List<(CatalogItem Item, List<string> Title, List<string> Author, string? FoldedAuthor)>(items.Count);
        var seen = new HashSet<long>();
        for (var at = 0; at < items.Count; at++)
        {
            if (at % CancellationStride == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var item = items[at];
            ArgumentNullException.ThrowIfNull(item);
            if (item.Id.Section != section)
            {
                throw new ArgumentException($"{item.Id} no es de la sección {section}.", nameof(items));
            }

            if (!seen.Add(item.Id.Id))
            {
                continue;
            }

            List<string> title;
            List<string> author;
            string? foldedAuthor;
            if (reusable is not null && reusable.TryGetValue(item.Id.Id, out var old) && previous!._documents[old].Item.Equals(item))
            {
                var document = previous._documents[old];
                title = [.. document.Tokens.Take(document.TitleCount).Select(id => previous._vocabulary[id])];
                author = [.. document.Tokens.Skip(document.TitleCount).Select(id => previous._vocabulary[id])];
                foldedAuthor = document.Author == NoAuthor ? null : previous._authorNames[document.Author];
            }
            else
            {
                title = SearchText.Tokens(item.Name);
                author = SearchText.Tokens(item.Author);
                foldedAuthor = item.Author is null ? null : SearchText.Fold(item.Author);
            }

            words.UnionWith(title);
            words.UnionWith(author);
            if (Start(item) is { } start && !paths.ContainsKey(start))
            {
                var ids = Ancestors(start, byId);
                var names = ids.SelectMany(id => byId.TryGetValue(id, out var category) ? SearchText.Tokens(category.Name) : []).ToList();
                words.UnionWith(names);
                paths[start] = (ids, names);
            }

            pending.Add((item, title, author, foldedAuthor));
        }

        var vocabulary = words.ToArray();
        Array.Sort(vocabulary, StringComparer.Ordinal);
        var idOf = new Dictionary<string, int>(vocabulary.Length, StringComparer.Ordinal);
        for (var id = 0; id < vocabulary.Length; id++)
        {
            idOf[vocabulary[id]] = id;
        }

        var shared = paths.ToDictionary(pair => pair.Key, pair => new CategoryPath(pair.Value.Ids, [.. pair.Value.Words.Select(word => idOf[word]).Distinct()]));
        var authors = new Dictionary<string, int>(StringComparer.Ordinal);
        var authorNames = new List<string>();
        var frequency = new int[vocabulary.Length];
        var lastSeen = new int[vocabulary.Length];
        Array.Fill(lastSeen, -1);
        var documents = new Document[pending.Count];
        for (var at = 0; at < pending.Count; at++)
        {
            var (item, title, author, foldedAuthor) = pending[at];
            var tokens = new int[title.Count + author.Count];
            for (var word = 0; word < tokens.Length; word++)
            {
                tokens[word] = idOf[word < title.Count ? title[word] : author[word - title.Count]];
            }

            var path = Start(item) is { } start ? shared[start] : _noPath;
            foreach (var id in tokens.Concat(path.Tokens))
            {
                if (lastSeen[id] != at)
                {
                    lastSeen[id] = at;
                    frequency[id]++;
                }
            }

            var authorKey = NoAuthor;
            if (foldedAuthor is not null && !authors.TryGetValue(foldedAuthor, out authorKey))
            {
                authorKey = authorNames.Count;
                authors[foldedAuthor] = authorKey;
                authorNames.Add(foldedAuthor);
            }

            documents[at] = new Document(item, tokens, title.Count, path, authorKey);
        }

        return new CatalogIndex(section, tree, vocabulary, frequency, documents, authors, [.. authorNames]);
    }

    public LocalSearchResult Search(CatalogQuery query, AdultContentPolicy policy, CancellationToken cancellationToken) =>
        Search(query, policy, tolerateTypos: true, cancellationToken);

    internal LocalSearchResult Search(CatalogQuery query, AdultContentPolicy policy, bool tolerateTypos, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Section != Section)
        {
            throw new ArgumentException($"La consulta es de {query.Section} y el índice de {Section}.", nameof(query));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var filter = new Filter(query.Filters, AuthorKey(query.Filters.Author));
        var skip = (long)(query.Page - 1) * CatalogQuery.PageSize;
        var words = SearchText.Words(query.Text);
        return words.Count == 0
            ? Browse(query.Sort, filter, policy, skip, cancellationToken)
            : Match(words, query.Sort, filter, policy, tolerateTypos, skip, cancellationToken);
    }

    private LocalSearchResult Browse(CatalogSort sort, Filter filter, AdultContentPolicy policy, long skip, CancellationToken cancellationToken)
    {
        var order = _orders[(int)OrderOf(sort == CatalogSort.Relevance ? CatalogSort.Newest : sort)];
        var visible = new List<CatalogItem>(CatalogQuery.PageSize);
        var total = 0;
        var hidden = 0;
        for (var at = 0; at < order.Length; at++)
        {
            if (at % CancellationStride == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ref readonly var document = ref _documents[order[at]];
            if (!filter.Accepts(document))
            {
                continue;
            }

            if (IsHidden(document.Item, policy))
            {
                hidden++;
                continue;
            }

            if (total >= skip && visible.Count < CatalogQuery.PageSize)
            {
                visible.Add(document.Item);
            }

            total++;
        }

        return new LocalSearchResult(visible, total, hidden, []);
    }

    private LocalSearchResult Match(IReadOnlyList<string> words, CatalogSort sort, Filter filter, AdultContentPolicy policy, bool tolerateTypos,
        long skip, CancellationToken cancellationToken)
    {
        var qualities = new byte[words.Count][];
        var corrections = new List<SpellingCorrection>();
        var approximateWords = 0;
        var everyWordMatches = true;
        for (var at = 0; at < words.Count; at++)
        {
            var word = words[at];
            var quality = qualities[at] = new byte[_vocabulary.Length];
            var direct = MarkExactAndPrefix(word, quality);
            var any = direct | (word.Length >= MinSubstring && MarkSubstrings(word, quality));
            if (!direct && tolerateTypos && approximateWords < MaxApproximateWords && IsTypoCandidate(word))
            {
                approximateWords++;
                cancellationToken.ThrowIfCancellationRequested();
                var variants = Variants(word, word.Length >= 8 ? 2 : 1);
                foreach (var id in variants)
                {
                    quality[id] = Math.Max(quality[id], Approximate);
                }

                if (variants.Count > 0)
                {
                    corrections.Add(new SpellingCorrection(word, _vocabulary[variants[0]]));
                    any = true;
                }
            }

            everyWordMatches &= any;
        }

        if (!everyWordMatches)
        {
            return new LocalSearchResult([], 0, 0, corrections);
        }

        var relevance = sort == CatalogSort.Relevance;
        var kind = relevance ? Order.Ties : OrderOf(sort);
        var ranks = _ranks[(int)kind];
        var keys = new List<long>();
        var hidden = 0;
        for (var at = 0; at < _documents.Length; at++)
        {
            if (at % CancellationStride == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ref readonly var document = ref _documents[at];
            if (!filter.Accepts(document))
            {
                continue;
            }

            var score = 0;
            var approximate = false;
            foreach (var quality in qualities)
            {
                var (best, direct) = Best(document, quality);
                if (best == 0)
                {
                    score = -1;
                    break;
                }

                score += best;
                approximate |= !direct;
            }

            if (score < 0)
            {
                continue;
            }

            if (IsHidden(document.Item, policy))
            {
                hidden++;
                continue;
            }

            score += Bonus(document, qualities);
            var key = (approximate ? 1L << 48 : 0) | (relevance ? (long)(ushort.MaxValue - score) << 32 : 0) | (uint)ranks[at];
            keys.Add(key);
        }

        keys.Sort();
        var order = _orders[(int)kind];
        var visible = new List<CatalogItem>(CatalogQuery.PageSize);
        for (var at = skip; at < keys.Count && visible.Count < CatalogQuery.PageSize; at++)
        {
            visible.Add(_documents[order[(int)(keys[(int)at] & uint.MaxValue)]].Item);
        }

        return new LocalSearchResult(visible, keys.Count, hidden, corrections);
    }

    private bool MarkExactAndPrefix(string word, byte[] quality)
    {
        var first = Array.BinarySearch(_vocabulary, word, StringComparer.Ordinal);
        if (first < 0)
        {
            first = ~first;
        }

        var any = false;
        for (var id = first; id < _vocabulary.Length && _vocabulary[id].StartsWith(word, StringComparison.Ordinal); id++)
        {
            quality[id] = _vocabulary[id].Length == word.Length ? Exact : Prefix;
            any = true;
        }

        return any;
    }

    private bool MarkSubstrings(string word, byte[] quality)
    {
        var any = false;
        for (var id = 0; id < _vocabulary.Length; id++)
        {
            if (quality[id] == 0 && _vocabulary[id].Length > word.Length && _vocabulary[id].Contains(word, StringComparison.Ordinal))
            {
                quality[id] = Substring;
                any = true;
            }
        }

        return any;
    }

    private List<int> Variants(string word, int maxDistance)
    {
        var found = new List<(int Distance, int Id)>();
        for (var id = 0; id < _vocabulary.Length; id++)
        {
            var candidate = _vocabulary[id];
            if (Math.Abs(candidate.Length - word.Length) <= maxDistance && Distance(word, candidate, maxDistance) is var distance && distance <= maxDistance)
            {
                found.Add((distance, id));
            }
        }

        found.Sort((left, right) => left.Distance != right.Distance ? left.Distance.CompareTo(right.Distance)
            : _frequency[left.Id] != _frequency[right.Id] ? _frequency[right.Id].CompareTo(_frequency[left.Id])
            : left.Id.CompareTo(right.Id));
        return [.. found.Take(MaxVariants).Select(variant => variant.Id)];
    }

    private static bool IsTypoCandidate(string word) =>
        word.Length >= MinApproximate && !word.EnumerateRunes().Any(Rune.IsDigit);

    private static int Distance(string source, string target, int max)
    {
        if (target.Length > 256)
        {
            return max + 1;
        }

        Span<int> rows = stackalloc int[3 * (target.Length + 1)];
        var beforePrevious = rows[..(target.Length + 1)];
        var previous = rows.Slice(target.Length + 1, target.Length + 1);
        var current = rows[(2 * (target.Length + 1))..];
        for (var column = 0; column <= target.Length; column++)
        {
            previous[column] = column;
        }

        for (var row = 1; row <= source.Length; row++)
        {
            current[0] = row;
            var rowMin = row;
            for (var column = 1; column <= target.Length; column++)
            {
                var cost = source[row - 1] == target[column - 1] ? 0 : 1;
                var value = Math.Min(Math.Min(previous[column] + 1, current[column - 1] + 1), previous[column - 1] + cost);
                if (row > 1 && column > 1 && source[row - 1] == target[column - 2] && source[row - 2] == target[column - 1])
                {
                    value = Math.Min(value, beforePrevious[column - 2] + 1);
                }

                current[column] = value;
                rowMin = Math.Min(rowMin, value);
            }

            if (rowMin > max)
            {
                return max + 1;
            }

            var recycled = beforePrevious;
            beforePrevious = previous;
            previous = current;
            current = recycled;
        }

        return previous[target.Length];
    }

    private static (int Best, bool Direct) Best(in Document document, byte[] quality)
    {
        var best = 0;
        var direct = false;
        var tokens = document.Tokens;
        for (var at = 0; at < tokens.Length; at++)
        {
            Consider(quality[tokens[at]], at < document.TitleCount ? TitleWeight : AuthorWeight, ref best, ref direct);
        }

        foreach (var id in document.Path.Tokens)
        {
            Consider(quality[id], CategoryWeight, ref best, ref direct);
        }

        return (best, direct);

        static void Consider(byte quality, int weight, ref int best, ref bool direct)
        {
            if (quality != 0)
            {
                best = Math.Max(best, quality * weight);
                direct |= quality != Approximate;
            }
        }
    }

    private static int Bonus(in Document document, byte[][] qualities)
    {
        if (document.TitleCount < qualities.Length)
        {
            return 0;
        }

        var last = qualities.Length - 1;
        for (var at = 0; at < last; at++)
        {
            if (qualities[at][document.Tokens[at]] != Exact)
            {
                return 0;
            }
        }

        return qualities[last][document.Tokens[last]] switch
        {
            Exact when document.TitleCount == qualities.Length => TitleEqualsBonus,
            Exact or Prefix => TitleStartsBonus,
            _ => 0,
        };
    }

    private static bool IsHidden(CatalogItem item, AdultContentPolicy policy) =>
        policy == AdultContentPolicy.Hide && item.Rating == ContentRating.Adult;

    private int AuthorKey(string author) =>
        author.Length == 0 ? NoAuthor : _authors.TryGetValue(SearchText.Fold(author), out var key) ? key : int.MinValue;

    private static Order OrderOf(CatalogSort sort) => sort switch
    {
        CatalogSort.Newest => Order.Newest,
        CatalogSort.Updated => Order.Updated,
        CatalogSort.MostDownloaded => Order.Downloads,
        _ => Order.Ties,
    };

    private static int[] Sorted(Document[] documents, Order order)
    {
        var positions = Enumerable.Range(0, documents.Length).ToArray();
        Comparison<CatalogItem> compare = order switch
        {
            Order.Ties => (left, right) => (right.Metrics.Likes ?? 0).CompareTo(left.Metrics.Likes ?? 0) is var likes && likes != 0
                ? likes
                : Descending(left.Updated?.UtcTicks, right.Updated?.UtcTicks),
            Order.Newest => (left, right) => Descending(left.Added?.UtcTicks, right.Added?.UtcTicks),
            Order.Updated => (left, right) => Descending(left.Updated?.UtcTicks, right.Updated?.UtcTicks),
            _ => (left, right) => Descending(left.Metrics.Downloads, right.Metrics.Downloads),
        };
        Array.Sort(positions, (left, right) =>
        {
            var (first, second) = (documents[left].Item, documents[right].Item);
            var result = compare(first, second);
            return result != 0 ? result : second.Id.Id.CompareTo(first.Id.Id);
        });
        return positions;
    }

    private static int Descending(long? left, long? right) => (left, right) switch
    {
        (null, null) => 0,
        (null, _) => 1,
        (_, null) => -1,
        _ => right!.Value.CompareTo(left!.Value),
    };

    private static long? Start(CatalogItem item) => item.Category?.Id ?? item.Root?.Id;

    private static long[] Ancestors(long start, Dictionary<long, CatalogCategory> byId)
    {
        var ids = new List<long>();
        long? at = start;
        while (at is { } id && ids.Count < MaxDepth && !ids.Contains(id))
        {
            ids.Add(id);
            at = byId.TryGetValue(id, out var category) ? category.ParentId : null;
        }

        return [.. ids];
    }

    private static (List<CatalogCategory> Tree, Dictionary<long, CatalogCategory> ById) Merge(IReadOnlyList<CatalogCategory> categories,
        IReadOnlyList<CatalogItem> items)
    {
        var tree = new List<CatalogCategory>(categories.Count);
        var byId = new Dictionary<long, CatalogCategory>(categories.Count);
        foreach (var category in categories)
        {
            Add(category);
        }

        foreach (var item in items)
        {
            if (item?.Root is { } root && !byId.ContainsKey(root.Id))
            {
                Add(root with { ParentId = null });
            }

            if (item?.Category is { } leaf && !byId.ContainsKey(leaf.Id))
            {
                Add(leaf.ParentId is not null ? leaf : leaf with { ParentId = item.Root is { } parent && parent.Id != leaf.Id ? parent.Id : null });
            }
        }

        return (tree, byId);

        void Add(CatalogCategory category)
        {
            if (byId.TryAdd(category.Id, category))
            {
                tree.Add(category);
            }
        }
    }

    private sealed record CategoryPath(long[] Ids, int[] Tokens);

    private readonly record struct Document(CatalogItem Item, int[] Tokens, int TitleCount, CategoryPath Path, int Author);

    private readonly struct Filter(CatalogFilters filters, int author)
    {
        public bool Accepts(in Document document)
        {
            if (filters.Include.Count > 0 && !Intersects(document.Path.Ids, filters.Include))
            {
                return false;
            }

            if (filters.Exclude.Count > 0 && Intersects(document.Path.Ids, filters.Exclude))
            {
                return false;
            }

            if (author != NoAuthor && document.Author != author)
            {
                return false;
            }

            return filters.Dates is not { } dates
                || dates.Contains(dates.Field == CatalogDateField.Added ? document.Item.Added : document.Item.Updated);
        }

        private static bool Intersects(long[] path, IReadOnlyList<long> ids)
        {
            foreach (var id in path)
            {
                for (var at = 0; at < ids.Count; at++)
                {
                    if (ids[at] == id)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
