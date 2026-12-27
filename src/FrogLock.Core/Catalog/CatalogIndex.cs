using System.Globalization;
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

    private static readonly CategoryPath _noPath = new([]);

    private readonly string[] _vocabulary;

    private readonly int[] _frequency;

    private readonly Document[] _documents;

    private readonly Dictionary<string, int> _authors;

    private readonly string[] _authorNames;

    private Dictionary<long, CatalogCategory> _byId = [];

    private readonly int[][] _orders;

    private readonly int[][] _ranks;

    private long? _skins;

    private IReadOnlyDictionary<long, IReadOnlyList<long>> _collectionHeroes = new Dictionary<long, IReadOnlyList<long>>();

    private long _week;

    private Recommendation? _recommended;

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
        _ranks = [.. _orders.Select(Ranks)];
    }

    private static int[] Ranks(int[] positions)
    {
        var ranks = new int[positions.Length];
        for (var at = 0; at < positions.Length; at++)
        {
            ranks[positions[at]] = at;
        }

        return ranks;
    }

    private sealed record Recommendation(OwnedItems Owned, int[] Order, int[] Ranks);

    private enum Order
    {
        Ties,
        Newest,
        Updated,
        Downloads,
        Likes,
        Trending,
    }

    internal const double TrendLikeWeight = 20;

    internal const double TrendAgeOffsetDays = 2;

    internal const double TrendGravity = 1.4;

    internal const int TrendMaxPerGroup = 2;

    internal const double RecommendedPriorViews = 1500;

    internal const double RecommendedFloor = 0.35;

    internal const double RecommendedDecayDays = 45;

    internal const double RecommendedHeroBoost = 0.5;

    internal const int RecommendedHeroMods = 3;

    internal const int NewcomerEvery = 8;

    internal const double NewcomerDays = 7;

    internal const long NewcomerViews = 1000;

    internal const int FeaturedPerWeek = 5;

    internal const int FeaturedMinItems = 20;

    private const int MaxWaitingScan = 64;

    public CatalogSection Section { get; }

    public int Count => _documents.Length;

    public IReadOnlyList<CatalogCategory> Categories { get; }

    public IReadOnlyList<CatalogCategory> Heroes { get; private init; } = [];

    public static CatalogIndex Build(CatalogSection section, IReadOnlyList<CatalogItem> items, IReadOnlyList<CatalogCategory> categories,
        CatalogIndex? previous = null, IReadOnlyDictionary<long, IReadOnlyList<long>>? collectionHeroes = null, DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(categories);
        var (tree, byId) = Merge(categories, items);
        var skins = categories.FirstOrDefault(category => CatalogTag.IsRoot(category, CatalogKind.Skin));
        IReadOnlyList<CatalogCategory> heroes = skins is null ? [] : [.. categories.Where(category => category.ParentId == skins.Id)];
        var heroNames = section == CatalogSection.Collection ? NamesOf(heroes) : [];
        collectionHeroes ??= new Dictionary<long, IReadOnlyList<long>>();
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
        var paths = new Dictionary<long, CategoryPath>();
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
                paths[start] = new CategoryPath(Ancestors(start, byId));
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

            var path = section == CatalogSection.Collection ? new CategoryPath(HeroesOf(item, title, heroNames, collectionHeroes))
                : Start(item) is { } start ? paths[start] : _noPath;
            foreach (var id in tokens)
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

        return new CatalogIndex(section, tree, vocabulary, frequency, documents, authors, [.. authorNames])
        {
            _byId = byId,
            _skins = skins?.Id,
            _collectionHeroes = collectionHeroes,
            _week = FeaturedWeek(now ?? DateTimeOffset.UnixEpoch),
            Heroes = heroes,
        };
    }

    private static List<(long Id, List<string> Words)> NamesOf(IReadOnlyList<CatalogCategory> heroes) =>
        [.. heroes.Select(hero => (hero.Id, Words: SearchText.Tokens(hero.Name)))
            .Select(hero => hero.Words is ["the", _, ..] ? hero with { Words = hero.Words[1..] } : hero)
            .Where(hero => hero.Words.Count > 0)];

    private static long[] HeroesOf(CatalogItem collection, List<string> title, List<(long Id, List<string> Words)> names,
        IReadOnlyDictionary<long, IReadOnlyList<long>> read)
    {
        var named = names.Where(hero => Names(title, hero.Words)).Select(hero => hero.Id);
        return [.. read.GetValueOrDefault(collection.Id.Id, []).Concat(named).Distinct()];

        static bool Names(List<string> title, List<string> hero)
        {
            for (var at = 0; at + hero.Count <= title.Count; at++)
            {
                var word = 0;
                while (word < hero.Count && title[at + word] == hero[word])
                {
                    word++;
                }

                if (word == hero.Count)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public bool KnowsHeroesOf(ProviderItemId collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return _collectionHeroes.ContainsKey(collection.Id);
    }

    public IReadOnlyDictionary<long, long?> HeroesOf(IReadOnlySet<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var found = new Dictionary<long, long?>();
        foreach (ref readonly var document in _documents.AsSpan())
        {
            if (ids.Contains(document.Item.Id.Id) && document.Path.Ids is { Length: > 0 } path)
            {
                var hero = HeroIn(path);
                if (hero is not null || !path.Contains(_skins ?? 0))
                {
                    found[document.Item.Id.Id] = hero;
                }
            }
        }

        return found;
    }

    public long? HeroOf(CatalogCategory? category, CatalogCategory? parent) =>
        new[] { category, parent }.OfType<CatalogCategory>().Select(one => HeroIn(Ancestors(one.Id, _byId))).FirstOrDefault(hero => hero is not null);

    private long? HeroIn(long[] path)
    {
        foreach (var id in path)
        {
            if (Heroes.Any(hero => hero.Id == id))
            {
                return id;
            }
        }

        return null;
    }

    public bool Accepts(CatalogItem item, CatalogFilters filters)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(filters);
        var path = Section == CatalogSection.Collection ? HeroesOf(item, SearchText.Tokens(item.Name), NamesOf(Heroes), _collectionHeroes)
            : Start(item) is { } start ? Ancestors(start, _byId) : [];
        path = item.Root is { } root && !path.Contains(root.Id) ? [.. path, root.Id] : path;
        var author = item.Author is null ? "" : SearchText.Fold(item.Author);
        return (filters.Author.Length == 0 || author == SearchText.Fold(filters.Author)) && Accepts(item, path, filters);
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
        policy = query.Filters.AdultOnly && policy == AdultContentPolicy.Hide ? AdultContentPolicy.Show : policy;
        var skip = (long)(query.Page - 1) * CatalogQuery.PageSize;
        var words = SearchText.Words(query.Text);
        return words.Count == 0
            ? Browse(OrderFor(query, words).Order, filter, policy, skip, cancellationToken)
            : Match(words, query, filter, policy, tolerateTypos, skip, cancellationToken);
    }

    internal IEnumerable<CatalogItem> Recommended(OwnedItems owned) => Recommend(owned).Order.Select(at => _documents[at].Item);

    private (int[] Order, int[] Ranks) OrderFor(CatalogQuery query, IReadOnlyList<string> words)
    {
        if (query.Sort != CatalogSort.Recommended)
        {
            var known = (int)(query.Sort != CatalogSort.Relevance ? OrderOf(query.Sort) : words.Count == 0 ? Order.Newest : Order.Ties);
            return (_orders[known], _ranks[known]);
        }

        var recommended = Recommend(query.Owned);
        if (Section != CatalogSection.Collection || query.Filters.Include.Count == 0)
        {
            return (recommended.Order, recommended.Ranks);
        }

        int[] byHero = [.. recommended.Order.OrderBy(at => Place(_documents[at].Path.Ids, query.Filters.Include))];
        return (byHero, Ranks(byHero));

        static int Place(long[] heroes, IReadOnlyList<long> wanted) => Array.FindIndex(heroes, wanted.Contains) is >= 0 and var place ? place : int.MaxValue;
    }

    private LocalSearchResult Browse(int[] order, Filter filter, AdultContentPolicy policy, long skip, CancellationToken cancellationToken)
    {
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

    private LocalSearchResult Match(IReadOnlyList<string> words, CatalogQuery query, Filter filter, AdultContentPolicy policy, bool tolerateTypos,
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

        var relevance = query.Sort == CatalogSort.Relevance;
        var (order, ranks) = OrderFor(query, words);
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
        CatalogSort.MostLiked => Order.Likes,
        CatalogSort.Trending => Order.Trending,
        _ => Order.Ties,
    };

    private static int[] Sorted(Document[] documents, Order order)
    {
        if (order == Order.Trending)
        {
            return Trending(documents);
        }

        var positions = Enumerable.Range(0, documents.Length).ToArray();
        Comparison<CatalogItem> compare = order switch
        {
            Order.Ties => (left, right) => (right.Metrics.Likes ?? 0).CompareTo(left.Metrics.Likes ?? 0) is var likes && likes != 0
                ? likes
                : Descending(left.Updated?.UtcTicks, right.Updated?.UtcTicks),
            Order.Newest => (left, right) => Descending(left.Added?.UtcTicks, right.Added?.UtcTicks),
            Order.Updated => (left, right) => Descending(left.Updated?.UtcTicks, right.Updated?.UtcTicks),
            Order.Likes => (left, right) => Descending(left.Metrics.Likes, right.Metrics.Likes) is var likes && likes != 0
                ? likes
                : Descending(left.Added?.UtcTicks, right.Added?.UtcTicks),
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

    public static double TrendScore(CatalogItem item, DateTimeOffset newest, DateTimeOffset oldest)
    {
        var added = item.Added ?? oldest;
        var days = Math.Max(0, (newest - added).TotalDays);
        var interest = (item.Metrics.Views ?? 0) + (TrendLikeWeight * (item.Metrics.Likes ?? 0)) + 1;
        return interest / Math.Pow(days + TrendAgeOffsetDays, TrendGravity);
    }

    private static int[] Trending(Document[] documents)
    {
        if (documents.Length == 0)
        {
            return [];
        }

        var dated = documents.Select(document => document.Item.Added).OfType<DateTimeOffset>().ToList();
        var newest = dated.Count > 0 ? dated.Max() : DateTimeOffset.UnixEpoch;
        var oldest = dated.Count > 0 ? dated.Min() : DateTimeOffset.UnixEpoch;
        var scores = documents.Select(document => TrendScore(document.Item, newest, oldest)).ToArray();
        return [.. Spread(documents, scores, ByScore(documents, scores, Enumerable.Range(0, documents.Length)), [])];
    }

    private static int[] ByScore(Document[] documents, double[] scores, IEnumerable<int> which)
    {
        var positions = which.ToArray();
        Array.Sort(positions, (left, right) => scores[right].CompareTo(scores[left]) is var result && result != 0
            ? result
            : documents[right].Item.Id.Id.CompareTo(documents[left].Item.Id.Id));
        return positions;
    }

    private Recommendation Recommend(OwnedItems owned)
    {
        if (_recommended is { } known && known.Owned.Equals(owned))
        {
            return known;
        }

        var order = Section == CatalogSection.Collection ? Collections(_documents, _week) : Recommended(_documents, _skins, owned);
        return _recommended = new Recommendation(owned, order, Ranks(order));
    }

    private static int[] Collections(Document[] documents, long week)
    {
        var featured = documents.Select(document => document.Item)
            .Where(item => item.ItemCount >= FeaturedMinItems && item.Rating != ContentRating.Adult && !item.Name.Contains("nsfw", StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => Draw(week, item.Id.Id))
            .Take(FeaturedPerWeek)
            .Select(item => item.Id.Id)
            .ToHashSet();
        return [.. Enumerable.Range(0, documents.Length)
            .OrderByDescending(at => featured.Contains(documents[at].Item.Id.Id))
            .ThenByDescending(at => documents[at].Item.ItemCount ?? 0)
            .ThenBy(at => documents[at].Item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(at => documents[at].Item.Id.Id)];
    }

    internal static long FeaturedWeek(DateTimeOffset now) => (now.ToUnixTimeSeconds() / 86_400 + 3) / 7;

    internal static ulong Draw(long week, long collection)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var letter in Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{week}:{collection}")))
        {
            hash = unchecked((hash ^ letter) * 0x100000001b3UL);
        }

        return hash;
    }

    private static int[] Recommended(Document[] documents, long? skins, OwnedItems owned)
    {
        long views = 0;
        long likes = 0;
        var newest = DateTimeOffset.MinValue;
        var heroes = new Dictionary<long, int>();
        foreach (ref readonly var document in documents.AsSpan())
        {
            views += document.Item.Metrics.Views ?? 0;
            likes += document.Item.Metrics.Likes ?? 0;
            newest = Touched(document.Item) is { } touched && touched > newest ? touched : newest;
            if (owned.Contains(document.Item.Id.Id) && Hero(document) is { } hero)
            {
                heroes[hero] = heroes.GetValueOrDefault(hero) + 1;
            }
        }

        var mean = views > 0 ? (double)likes / views : 0;
        var scores = new double[documents.Length];
        for (var at = 0; at < documents.Length; at++)
        {
            ref readonly var document = ref documents[at];
            var seen = (double)(document.Item.Metrics.Views ?? 0);
            var liked = mean > 0 ? ((document.Item.Metrics.Likes ?? 0) + (RecommendedPriorViews * mean)) / (seen + RecommendedPriorViews) / mean : 1;
            var alive = Touched(document.Item) is { } touched ? Math.Exp(-(newest - touched).TotalDays / RecommendedDecayDays) : 0;
            var mine = Hero(document) is { } hero ? Math.Min(heroes.GetValueOrDefault(hero), RecommendedHeroMods) / (double)RecommendedHeroMods : 0;
            scores[at] = Math.Sqrt(liked) * Math.Log10(seen + 10) * (RecommendedFloor + ((1 - RecommendedFloor) * alive)) * (1 + (RecommendedHeroBoost * mine));
        }

        var all = Enumerable.Range(0, documents.Length).ToLookup(at => owned.Contains(documents[at].Item.Id.Id));
        var fresh = ByScore(documents, scores, all[false].Where(at => documents[at].Item is var item
            && item.Added is { } added && (newest - added).TotalDays <= NewcomerDays && (item.Metrics.Views ?? 0) < NewcomerViews));
        return [.. Spread(documents, scores, ByScore(documents, scores, all[false]), fresh), .. ByScore(documents, scores, all[true])];

        static DateTimeOffset? Touched(CatalogItem item) => item.Updated ?? item.Added;

        long? Hero(in Document document) => skins is { } root && document.Path.Ids is [.., var hero, var top] && top == root ? hero : null;
    }

    private static List<int> Spread(Document[] documents, double[] scores, int[] byScore, int[] newcomers)
    {
        var window = CatalogQuery.PageSize;
        var placed = new List<int>(byScore.Length);
        var taken = new bool[documents.Length];
        var waiting = new List<int>();
        var next = 0;
        var nextNewcomer = 0;
        while (placed.Count < byScore.Length)
        {
            var at = placed.Count;
            if (nextNewcomer < newcomers.Length && (at + 1) % NewcomerEvery == 0 && Newcomer() is >= 0 and var newcomer)
            {
                waiting.Remove(newcomer);
                Place(newcomer);
                continue;
            }

            var chosen = -1;
            var fromWaiting = -1;
            for (var wait = 0; wait < waiting.Count && wait < MaxWaitingScan; wait++)
            {
                if (Fits(waiting[wait]))
                {
                    chosen = waiting[wait];
                    fromWaiting = wait;
                    break;
                }
            }

            while (next < byScore.Length && (chosen < 0 || scores[byScore[next]] > scores[chosen]))
            {
                var candidate = byScore[next++];
                if (taken[candidate])
                {
                    continue;
                }

                if (Fits(candidate))
                {
                    chosen = candidate;
                    fromWaiting = -1;
                    break;
                }

                waiting.Add(candidate);
            }

            if (chosen < 0)
            {
                chosen = waiting[0];
                fromWaiting = 0;
            }

            if (fromWaiting >= 0)
            {
                waiting.RemoveAt(fromWaiting);
            }

            Place(chosen);

            void Place(int which)
            {
                placed.Add(which);
                taken[which] = true;
            }

            int Newcomer()
            {
                while (nextNewcomer < newcomers.Length && taken[newcomers[nextNewcomer]])
                {
                    nextNewcomer++;
                }

                for (var look = nextNewcomer; look < newcomers.Length && look < nextNewcomer + MaxWaitingScan; look++)
                {
                    if (!taken[newcomers[look]] && Fits(newcomers[look]))
                    {
                        return newcomers[look];
                    }
                }

                return -1;
            }

            bool Fits(int candidate)
            {
                ref readonly var document = ref documents[candidate];
                var group = Group(document);
                var sameGroup = 0;
                for (var back = Math.Max(0, at - window + 1); back < at; back++)
                {
                    ref readonly var earlier = ref documents[placed[back]];
                    if (document.Author != NoAuthor && earlier.Author == document.Author)
                    {
                        return false;
                    }

                    if (group is { } mine && Group(earlier) == mine && ++sameGroup >= TrendMaxPerGroup)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        return placed;
    }

    private static long? Group(in Document document) => document.Path.Ids switch
    {
        [] => null,
        [var only] => only,
        var ids => ids[^2],
    };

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

            if (item is { Root: { } parent, Category: { } leaf } && !byId.ContainsKey(leaf.Id))
            {
                byId.Add(leaf.Id, leaf with { ParentId = parent.Id });
            }
        }

        foreach (var item in items)
        {
            if (item is { Root: null, Category: { } only })
            {
                Add(only);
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

    private sealed record CategoryPath(long[] Ids);

    private readonly record struct Document(CatalogItem Item, int[] Tokens, int TitleCount, CategoryPath Path, int Author);

    private readonly struct Filter(CatalogFilters filters, int author)
    {
        public bool Accepts(in Document document)
        {
            return (author == NoAuthor || document.Author == author) && CatalogIndex.Accepts(document.Item, document.Path.Ids, filters);
        }
    }

    private static bool Accepts(CatalogItem item, long[] path, CatalogFilters filters) =>
        (filters.Include.Count == 0 || Intersects(path, filters.Include))
        && (filters.Exclude.Count == 0 || !Intersects(path, filters.Exclude))
        && (!filters.AdultOnly || item.Rating == ContentRating.Adult)
        && !(filters.HideObsolete && item.IsObsolete)
        && (filters.MinItems is not { } min || item.ItemCount >= min)
        && (filters.MaxItems is not { } max || item.ItemCount <= max)
        && (filters.AddedSince is not { } added || item.Added >= added)
        && (filters.UpdatedSince is not { } updated || item.Updated >= updated);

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
