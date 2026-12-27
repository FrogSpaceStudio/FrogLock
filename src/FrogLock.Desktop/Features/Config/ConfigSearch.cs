using System.Collections.Concurrent;
using System.Globalization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Core.Personalization.Performance;

namespace FrogLock.Desktop.Features.Config;

public enum SettingHome
{
    Commands,

    Engine,

    Presets,
}

public sealed record FoundSetting(string Code, string? Title, SettingHome Home);

public sealed record FoundText(string Before, string Match, string After);

public static class ConfigSearch
{
    private static readonly ConcurrentDictionary<string, Index> _indexes = new(StringComparer.Ordinal);

    internal static IReadOnlyDictionary<string, string[]> Aliases { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["r_aspectratio"] = ["fov", "stretched", "field of view"],

        ["fps_max"] = ["framerate cap"],
        ["fps_max_ui"] = ["framerate cap"],
        ["cl_showfps"] = ["framerate"],

        ["rate"] = ["bandwidth"],

        ["cl_hud_telemetry_net_quality_graph_show"] = ["packet loss", "jitter"],
        ["cl_hud_telemetry_net_misdelivery_show"] = ["packet loss"],

        ["voice_vox"] = ["push to talk", "ptt"],

        ["zoom_sensitivity_ratio"] = ["ads"],
        ["cl_citadel_zoom_is_toggle"] = ["ads"],

        ["engine_no_focus_sleep"] = ["alt tab"],
        ["snd_mute_losefocus"] = ["alt tab"],

        ["citadel_reduce_camera_shake"] = ["screen shake"],
        ["r_farz"] = ["render distance"],
        ["r_depth_of_field"] = ["dof"],
        ["r_citadel_antialiasing"] = ["aa"],
    };

    public static IReadOnlyList<FoundSetting> All => Current.Settings;

    private static Index Current => _indexes.GetOrAdd(CultureInfo.CurrentUICulture.Name, _ => new Index());

    public static IReadOnlyList<FoundSetting> Find(string text) => Find(text, []);

    public static IReadOnlyList<FoundSetting> Find(string text, IEnumerable<string> ownCommands)
    {
        var query = Read(text, ownCommands);
        if (query.IsBlank)
        {
            return [];
        }

        var index = Current;
        var own = ownCommands.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(code => (Code: code, Known: index.Find(code)))
            .Where(command => command.Known is null or { Setting.Home: SettingHome.Presets })
            .ToDictionary(command => command.Code, command => new Entry(new FoundSetting(command.Code, command.Known?.Setting.Title, SettingHome.Commands)),
                StringComparer.OrdinalIgnoreCase);
        return
        [
            .. index.Entries.Where(entry => !own.ContainsKey(entry.Setting.Code)).Concat(own.Values)
                .Select(entry => (entry.Setting, Hit: query.In(entry)))
                .Where(found => found.Hit is not null)
                .OrderBy(found => found.Setting.Home)
                .ThenBy(found => found.Hit != Hit.ExactCode && found.Setting.Home == SettingHome.Engine && EngineSettings.Find(found.Setting.Code) is { Group: null })
                .ThenBy(found => found.Hit)
                .ThenBy(found => found.Setting.Code, StringComparer.Ordinal)
                .Select(found => found.Setting),
        ];
    }

    public static IReadOnlySet<string> Matching(IEnumerable<string> codes, string text)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var query = Read(text, []);
        var index = Current;
        return codes.Where(code => query.In(index.Find(code) ?? new Entry(new FoundSetting(code, null, SettingHome.Presets))) is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static FoundText Mark(string code, string text)
    {
        ArgumentNullException.ThrowIfNull(code);
        var query = Read(text, [code]);
        var match = query.IsBlank ? null
            : code.Contains(query.Whole, StringComparison.OrdinalIgnoreCase) ? query.Whole
            : query.Words.All(word => code.Contains(word, StringComparison.OrdinalIgnoreCase)) ? query.Words[0]
            : null;
        if (match is null)
        {
            return new FoundText(code, "", "");
        }

        var start = code.IndexOf(match, StringComparison.OrdinalIgnoreCase);
        var end = start + match.Length;
        return new FoundText(code[..start], code[start..end], code[end..]);
    }

    private static Query Read(string text, IEnumerable<string> ownCommands)
    {
        var query = new Query(text);
        var index = Current;
        return query.Words is [var first, _, ..]
            && (index.Find(first) is not null || ownCommands.Contains(first, StringComparer.OrdinalIgnoreCase))
            && !index.Entries.Exists(entry => query.In(entry) is not null) ? new Query(first) : query;
    }

    private static string Fold(string text) =>
        string.Join('_', text.Split('_').Select(SearchText.Fold))
            .Replace('ı', 'i')
            .Replace('ł', 'l')
            .Replace("ß", "ss", StringComparison.Ordinal)
            .Replace("œ", "oe", StringComparison.Ordinal);

    private enum Hit
    {
        ExactCode,
        StartOfCode,
        InsideCode,

        WordsOfCode,

        Title,

        Alias,
    }

    private sealed class Entry(FoundSetting setting)
    {
        public FoundSetting Setting { get; } = setting;

        public string Code { get; } = setting.Code.ToLowerInvariant();

        public string Title { get; } = Fold(setting.Title ?? "");

        public string[] Aliases { get; } = [.. ConfigSearch.Aliases.GetValueOrDefault(setting.Code, []).Select(Fold)];
    }

    private sealed class Index
    {
        private readonly Dictionary<string, Entry> _byCode = new(StringComparer.OrdinalIgnoreCase);

        public Index()
        {
            var commands = AutoexecCatalog.All.Select(command => new FoundSetting(command.Name, AutoexecTexts.Of(command.Name)?.Name, SettingHome.Commands));
            var presets = PerformanceCatalog.Configs.SelectMany(config => config.Values)
                .Select(value => PerformanceCatalog.Find(value.Name)?.Name ?? value.Name)
                .Order(StringComparer.Ordinal)
                .Select(convar => new FoundSetting(convar, ConVarNames.Of(convar), SettingHome.Presets));

            var engine = EngineSettings.Menu.Select(setting => new FoundSetting(setting.Name, EngineTexts.Title(setting.Name), SettingHome.Engine))
                .Concat(EngineSettings.Advanced.Select(setting => new FoundSetting(setting.Name, ConVarNames.Of(setting.Name), SettingHome.Engine)));

            foreach (var setting in commands.Concat(engine).Concat(presets))
            {
                if (!_byCode.ContainsKey(setting.Code))
                {
                    var entry = new Entry(setting);
                    _byCode.Add(setting.Code, entry);
                    Entries.Add(entry);
                }
            }

            Settings = [.. Entries.Select(entry => entry.Setting)];
        }

        public List<Entry> Entries { get; } = [];

        public IReadOnlyList<FoundSetting> Settings { get; }

        public Entry? Find(string code) => _byCode.GetValueOrDefault(code);
    }

    private sealed class Query
    {
        public Query(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            Words = Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Whole = string.Join('_', Words);
        }

        public string[] Words { get; }

        public string Whole { get; }

        public bool IsBlank => Words.Length == 0;

        public Hit? In(Entry entry)
        {
            if (IsBlank)
            {
                return null;
            }

            if (entry.Code.Contains(Whole, StringComparison.Ordinal))
            {
                return entry.Code.Length == Whole.Length ? Hit.ExactCode
                    : entry.Code.StartsWith(Whole, StringComparison.Ordinal) ? Hit.StartOfCode
                    : Hit.InsideCode;
            }

            var worst = Hit.WordsOfCode;
            foreach (var word in Words)
            {
                if (entry.Code.Contains(word, StringComparison.Ordinal))
                {
                    continue;
                }

                if (entry.Title.Contains(word, StringComparison.Ordinal))
                {
                    worst = worst > Hit.Title ? worst : Hit.Title;
                }
                else if (Array.Exists(entry.Aliases, alias => alias.Contains(word, StringComparison.Ordinal)))
                {
                    worst = Hit.Alias;
                }
                else
                {
                    return null;
                }
            }

            return worst;
        }
    }
}
