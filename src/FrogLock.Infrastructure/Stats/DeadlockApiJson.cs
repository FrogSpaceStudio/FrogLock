using System.Text.Json;
using FrogLock.Core.Stats;

namespace FrogLock.Infrastructure.Stats;

internal static class DeadlockApiJson
{
    public const int MaxDepth = 32;

    private static readonly JsonDocumentOptions _options = new() { MaxDepth = MaxDepth };

    public static JsonDocument Parse(byte[] body)
    {
        try
        {
            return JsonDocument.Parse(body, _options);
        }
        catch (JsonException exception)
        {
            throw new StatsShapeException("La respuesta no es un JSON válido.", exception);
        }
    }

    public static IReadOnlyDictionary<int, HeroInfo> Heroes(JsonElement root) =>
        Rows(root, row => Bool(row, "player_selectable") && !Bool(row, "disabled") ? Hero(row) : null)
            .GroupBy(hero => hero.Id).ToDictionary(group => group.Key, group => group.First());

    public static IReadOnlyDictionary<long, ItemInfo> Items(JsonElement root) =>
        Rows(root, row => new ItemInfo(Long(row, "id"), String(row, "name"),
                Image(OptionalString(row, "shop_image_small_webp") ?? OptionalString(row, "shop_image_webp")), OptionalInt(row, "item_tier") ?? 0))
            .GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.First());

    public static IReadOnlyList<RankInfo> Ranks(JsonElement root) =>
        Rows(root, row => new RankInfo(Int(row, "tier"), String(row, "name"))).OrderBy(rank => rank.Tier).ToList();

    public static IReadOnlyList<PlayerCard> Profiles(JsonElement root) =>
        Rows(root, row => Account(Long(row, "account_id")) is { } account
            ? new PlayerCard(account, String(row, "personaname"), Image(OptionalString(row, "avatarmedium") ?? OptionalString(row, "avatar")),
                OptionalInt(row, "matches_played_last_30d"), Image(OptionalString(row, "avatarfull")))
            : null);

    public static IReadOnlyList<MatchRecord> History(JsonElement root) =>
        Rows(root, row => new MatchRecord(
                Long(row, "match_id"),
                Int(row, "hero_id"),
                DateTimeOffset.FromUnixTimeSeconds(Long(row, "start_time")),
                TimeSpan.FromSeconds(Long(row, "match_duration_s")),
                Mode(OptionalInt(row, "match_mode"), OptionalInt(row, "game_mode")),
                Int(row, "match_result") == Int(row, "player_team"),
                Int(row, "player_kills"),
                Int(row, "player_deaths"),
                Int(row, "player_assists"),
                Int(row, "net_worth"),
                OptionalInt(row, "last_hits") ?? 0,
                OptionalInt(row, "denies") ?? 0,
                OptionalInt(row, "hero_level") ?? 0))
            .OrderByDescending(match => match.Start).ToList();

    public static IReadOnlyDictionary<StatsMetric, MetricSpread> Metrics(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new StatsShapeException("Las cifras no son un objeto.");
        }

        (StatsMetric Metric, string Key)[] keys =
        [
            (StatsMetric.DamagePerMinute, "player_damage_per_min"), (StatsMetric.SoulsPerMinute, "net_worth_per_min"),
            (StatsMetric.Accuracy, "accuracy"), (StatsMetric.CritRate, "crit_shot_rate"), (StatsMetric.Kda, "kda"),
            (StatsMetric.LastHits, "last_hits"), (StatsMetric.Deaths, "deaths"), (StatsMetric.ObjectiveDamagePerMinute, "boss_damage_per_min"),
        ];
        var metrics = new Dictionary<StatsMetric, MetricSpread>();
        foreach (var (metric, key) in keys)
        {
            if (root.TryGetProperty(key, out var spread) && TryRow(() => new MetricSpread(Double(spread, "avg"), Double(spread, "percentile10"),
                    Double(spread, "percentile25"), Double(spread, "percentile50"), Double(spread, "percentile75"), Double(spread, "percentile90")),
                    out var value))
            {
                metrics[metric] = value!;
            }
        }

        return metrics;
    }

    public static IReadOnlyList<HeroRecord> HeroStats(JsonElement root) =>
        Rows(root, row => new HeroRecord(
            Int(row, "hero_id"),
            Int(row, "matches_played"),
            Int(row, "wins"),
            Int(row, "kills"),
            Int(row, "deaths"),
            Int(row, "assists"),
            TimeSpan.FromSeconds(OptionalLong(row, "time_played") ?? 0),
            OptionalDouble(row, "networth_per_min") ?? 0,
            OptionalDouble(row, "damage_per_min") ?? 0,
            OptionalDouble(row, "accuracy") ?? 0,
            DateTimeOffset.FromUnixTimeSeconds(OptionalLong(row, "last_played") ?? 0)));

    public static IReadOnlyList<PeerRecord> Peers(JsonElement root, string idKey) =>
        Rows(root, row => Account(Long(row, idKey)) is { } account
            ? new PeerRecord(account, Int(row, "matches_played"), Int(row, "wins"),
                row.TryGetProperty("matches", out var ids) && ids.ValueKind == JsonValueKind.Array
                    ? ids.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out _)).Select(id => id.GetInt64()).ToList()
                    : [])
            : null);

    public static PlayerRank? Rank(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new StatsShapeException("El rango no es un objeto.");
        }

        if (OptionalInt(root, "rank") is not { } tier || OptionalInt(root, "badge") is 0 or null)
        {
            return null;
        }

        DateTimeOffset? last = root.TryGetProperty("last_match", out var match) && match.ValueKind == JsonValueKind.Object
            && OptionalLong(match, "start_time") is { } start ? DateTimeOffset.FromUnixTimeSeconds(start) : null;
        return new PlayerRank(tier, OptionalInt(root, "subrank") ?? 0, last);
    }

    public static IReadOnlyList<RankShare> RankShares(JsonElement root) =>
        Rows(root, row => (Tier: Int(row, "rank"), Players: Long(row, "players")))
            .GroupBy(row => row.Tier).OrderBy(group => group.Key).Select(group => new RankShare(group.Key, group.Sum(row => row.Players))).ToList();

    public static IReadOnlyList<ItemUsage> ItemUsages(JsonElement root) =>
        Rows(root, row => new ItemUsage(Long(row, "item_id"), Int(row, "matches"), Int(row, "wins")));

    public static IReadOnlyList<HeroMatchup> Matchups(JsonElement root, int heroId) =>
        Rows(root, row => Int(row, "hero_id") == heroId ? new HeroMatchup(Int(row, "enemy_hero_id"), Int(row, "matches_played"), Int(row, "wins")) : null);

    public static MatchDetail Match(JsonElement root)
    {
        var info = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("match_info", out var nested) ? nested : root;
        if (info.ValueKind != JsonValueKind.Object || !info.TryGetProperty("players", out var playersElement) || playersElement.ValueKind != JsonValueKind.Array)
        {
            throw new StatsShapeException("La partida no trae sus jugadores.");
        }

        var slots = new Dictionary<int, int>();
        foreach (var player in playersElement.EnumerateArray())
        {
            if (player.ValueKind == JsonValueKind.Object && OptionalInt(player, "player_slot") is { } slot && OptionalInt(player, "hero_id") is { } hero)
            {
                slots[slot] = hero;
            }
        }

        var players = Rows(playersElement, player => Player(player, slots))
            .OrderBy(player => player.Team).ToList();
        var objectives = info.TryGetProperty("objectives", out var objectivesElement) && objectivesElement.ValueKind == JsonValueKind.Array
            ? Rows(objectivesElement, objective => OptionalLong(objective, "destroyed_time_s") is > 0 and var at
                ? new ObjectiveLoss(TimeSpan.FromSeconds(at), Objective(OptionalInt(objective, "team_objective_id")), Int(objective, "team"))
                : null).OrderBy(objective => objective.At).ToList()
            : [];
        return new MatchDetail(
            Long(info, "match_id"),
            DateTimeOffset.FromUnixTimeSeconds(OptionalLong(info, "start_time") ?? 0),
            TimeSpan.FromSeconds(Long(info, "duration_s")),
            Mode(OptionalInt(info, "match_mode"), OptionalInt(info, "game_mode")),
            OptionalInt(info, "winning_team") ?? -1,
            players,
            objectives);
    }

    internal static ObjectiveKind Objective(int? id) => id switch
    {
        >= 1 and <= 4 => ObjectiveKind.Guardian,
        >= 5 and <= 8 => ObjectiveKind.Walker,
        10 or 11 => ObjectiveKind.Shrine,
        >= 12 and <= 15 => ObjectiveKind.BaseGuardian,
        0 or 9 => ObjectiveKind.Patron,
        _ => ObjectiveKind.Other,
    };

    internal static MatchMode Mode(int? matchMode, int? gameMode) => gameMode is not (null or 1)
        ? MatchMode.Other
        : matchMode switch
        {
            1 => MatchMode.Normal,
            4 => MatchMode.Ranked,
            _ => MatchMode.Other,
        };

    private static MatchPlayer? Player(JsonElement player, Dictionary<int, int> heroesBySlot)
    {
        var stats = player.TryGetProperty("stats", out var statsElement) && statsElement.ValueKind == JsonValueKind.Array
            ? statsElement.EnumerateArray().Where(point => point.ValueKind == JsonValueKind.Object).ToList()
            : [];
        var last = stats.Count > 0 ? stats[^1] : default;
        long Final(string key) => last.ValueKind == JsonValueKind.Object ? OptionalLong(last, key) ?? 0 : 0;
        var souls = stats.Select(point => OptionalLong(point, "time_stamp_s") is { } at && OptionalLong(point, "net_worth") is { } worth
                ? new SoulsPoint(TimeSpan.FromSeconds(at), (int)Math.Clamp(worth, 0, int.MaxValue))
                : null)
            .OfType<SoulsPoint>().OrderBy(point => point.At).ToList();
        var purchases = player.TryGetProperty("items", out var itemsElement) && itemsElement.ValueKind == JsonValueKind.Array
            ? Rows(itemsElement, item => OptionalLong(item, "item_id") is { } id && OptionalLong(item, "game_time_s") is { } at
                ? new ItemPurchase(id, TimeSpan.FromSeconds(Math.Max(0, at)),
                    OptionalLong(item, "sold_time_s") is > 0 and var sold ? TimeSpan.FromSeconds(sold) : null, Upgraded: false)
                : null).OrderBy(item => item.At).ToList()
            : [];
        var deaths = player.TryGetProperty("death_details", out var deathsElement) && deathsElement.ValueKind == JsonValueKind.Array
            ? Rows(deathsElement, death => OptionalDouble(death, "game_time_s") is { } at
                ? new DeathEvent(TimeSpan.FromSeconds(at), OptionalInt(death, "killer_player_slot") is { } killer && heroesBySlot.TryGetValue(killer, out var hero) ? hero : null,
                    TimeSpan.FromSeconds(Math.Max(0, OptionalDouble(death, "death_duration_s") ?? 0)))
                : null).OrderBy(death => death.At).ToList()
            : [];
        return new MatchPlayer(
            Account(OptionalLong(player, "account_id") ?? 0),
            Int(player, "team"),
            Int(player, "hero_id"),
            OptionalInt(player, "level") ?? 0,
            OptionalInt(player, "kills") ?? 0,
            OptionalInt(player, "deaths") ?? 0,
            OptionalInt(player, "assists") ?? 0,
            OptionalInt(player, "net_worth") ?? 0,
            OptionalInt(player, "last_hits") ?? 0,
            OptionalInt(player, "denies") ?? 0,
            Final("player_damage"),
            Final("boss_damage"),
            Final("player_healing"),
            Final("player_damage_taken"),
            Final("damage_mitigated"),
            Final("shots_hit"),
            Final("shots_missed"),
            (int)Math.Clamp(Final("headshot_kills"), 0, int.MaxValue),
            souls,
            purchases,
            deaths);
    }

    private static HeroInfo Hero(JsonElement row)
    {
        var images = row.TryGetProperty("images", out var element) && element.ValueKind == JsonValueKind.Object ? element : default;
        Uri? ImageOf(string key) => images.ValueKind == JsonValueKind.Object ? Image(OptionalString(images, key)) : null;
        return new HeroInfo(Int(row, "id"), String(row, "name"), ImageOf("icon_image_small_webp") ?? ImageOf("icon_image_small"),
            ImageOf("icon_hero_card_webp") ?? ImageOf("icon_hero_card"), ImageOf("background_image_webp") ?? ImageOf("background_image"));
    }

    private static SteamAccountId? Account(long value) => value switch
    {
        > 0 and <= uint.MaxValue => new SteamAccountId((uint)value),
        _ when value > (long)SteamAccountId.SteamId64Base && value - (long)SteamAccountId.SteamId64Base <= uint.MaxValue =>
            new SteamAccountId((uint)(value - (long)SteamAccountId.SteamId64Base)),
        _ => null,
    };

    private static Uri? Image(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    private static List<T> Rows<T>(JsonElement root, Func<JsonElement, T?> map)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new StatsShapeException("Se esperaba una lista.");
        }

        var rows = new List<T>();
        foreach (var row in root.EnumerateArray())
        {
            if (row.ValueKind == JsonValueKind.Object && TryRow(() => map(row), out var value) && value is not null)
            {
                rows.Add(value);
            }
        }

        return rows;
    }

    private static bool TryRow<T>(Func<T> map, out T? value)
    {
        try
        {
            value = map();
            return true;
        }
        catch (StatsShapeException)
        {
            value = default;
            return false;
        }
    }

    private static int Int(JsonElement row, string key) =>
        OptionalInt(row, key) ?? throw new StatsShapeException($"Falta el número «{key}».");

    private static long Long(JsonElement row, string key) =>
        OptionalLong(row, key) ?? throw new StatsShapeException($"Falta el número «{key}».");

    private static double Double(JsonElement row, string key) =>
        OptionalDouble(row, key) ?? throw new StatsShapeException($"Falta el número «{key}».");

    private static string String(JsonElement row, string key) =>
        OptionalString(row, key) is { Length: > 0 } text ? text : throw new StatsShapeException($"Falta el texto «{key}».");

    private static bool Bool(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

    private static int? OptionalInt(JsonElement row, string key) =>
        OptionalDouble(row, key) is { } number && number is >= int.MinValue and <= int.MaxValue ? (int)Math.Round(number) : null;

    private static long? OptionalLong(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.TryGetInt64(out var whole) ? whole : value.TryGetDouble(out var real) && real is >= long.MinValue and <= long.MaxValue ? (long)Math.Round(real) : null
            : null;

    private static double? OptionalDouble(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : null;

    private static string? OptionalString(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

internal sealed class StatsShapeException : Exception
{
    public StatsShapeException()
    {
    }

    public StatsShapeException(string message)
        : base(message)
    {
    }

    public StatsShapeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
