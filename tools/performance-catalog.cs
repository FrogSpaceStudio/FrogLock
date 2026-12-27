#:project ../src/FrogLock.Core/FrogLock.Core.csproj
#:property PublishAot=false

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Personalization.Performance;

const string Game = "SteamTracking/GameTracking-Deadlock";
const string OptimizationLock = "Sqooky/OptimizationLock";
const string OptimizationLockCommit = "235825230e0d1a2402fc4ce26ca2de7af5a38c0e";
const string OptiLock = "dacooderr/OptiLock";
const string OptiLockCommit = "906dacfa1679f919ff2b162690831ea81913e6df";
const string IgnoredFlag = "gameinfo_cannot_override";

DumpPin[] dumps =
[
    new("33e0801209b9f54be4ea284f3e521b030276d8db", "80edd67848db08180c9b15f30825e45e6dde3d4d865fd211952272ed426c1861", "765d814de6361c9f4a90c52768f09e4994aac655a7e423d309ac1d3c2fc788af"),
    new("58b3529cc17088df1eed5c39c6eeac72d7133b16", "93519bcbdfc64a7de9058784d8d1b87965bf41b8e51adb61fe420d373a34452e", "3f7b520970bbcc2b463d28d969f604d62c78c42205623532c57f9de072b94ea6"),
    new("8f572f6e834a7b7d5a8678147818099074a59cf8", "1eacd0df9f990a22c37b26f570828df7702476d09faba7550cc2c785e7c2e5a2", "344cb5b05968e786bdd6e327f7384d7e0610274aff4d1690e98435177f4ef1da"),
    new("37f9aebdc62766aa13748f73309b9b8120549833", "7a7376e383c3cb256ac3aca07fe14f308372659fb0d158f909b2630336a3f4f4", "f78f260183cc4412e94b4d4edb586bf034cf156b63842943fcc1146139a6f390"),
    new("0abfe676c64c7d24bd5340a46778e65a84be70ed", "d0cccd7a34f882cf346e8a6b151315d28c6704fa681a19e91164a851dbac5094", "603eff542197119c6c8a156614e6c2338064e370beb311cefd337fb6cea8bf23"),
    new("09f9017193cc65084ef86aff45b7b3458fb2db0c", "2b258e0108d02ce04ab9d5a06c90894be7f893f92535d93e76cd6168f659f47e", "e85a5e36bae95575a27e458bc14502e69dd20b49acc23ce8b12e8da18ea6b46d"),
    new("37c2518b18fb51058f81f08dbe153e1a8cfa2e63", "36830f459b1896b8cddf700f41e2060f544659499a2734d1f1b4876eaebc64f9", "cbc7415e4f4ff219540ae290704141db503d4800a61759e6e23fd84204ead145"),
    new("7ab0159c04b45703ca4f3e4c94042fe85cd821e9", "e9f7a1e7f3642c047fc90da3ec856b26d483396363a50108bf89434bb34c97aa", "b5a98d9098412b3856855a8192aa936eeb3859c0ac25cd472114be44f6bbd51b"),
];
const string StockSha256 = "3ee477b7ecb7a9f86c7822168fef1cc794a5bdfd54738b61d5ec910ac8a25a1c";

const string DetailScale = "sc_screen_size_lod_scale_override";
ConfigPin[] configs =
[
    new("eskay", "Eskay's Config", "Eskay", OptimizationLock, OptimizationLockCommit, "Eskay's config/gameinfo.gi", 1, "4bf68ba6bce1f5926b1692446d8d55aec5017f6e922bb4e02b5680a3b668aabd"),
    new("optimizationlock", "OptimizationLock", "Sqooky", OptimizationLock, OptimizationLockCommit, "Sqooky's .gi/gameinfo.gi", 2, "bf784fa056475fe4e12b2a8460f9cefc8bc48ae0033f21a570ab998de49c186b"),
    new("optilock-fps", "OptiLock FPS", "dacooderr", OptiLock, OptiLockCommit, "OptiLock FPS Config (Recommended)/gameinfo.gi", 3, "2c2ea84fa48bbdaaaea1d9b516b41eb6487371fb530cdd7edf1c6bebb94990b1"),
    new("optilock-potato", "OptiLock Potato", "dacooderr", OptiLock, OptiLockCommit, "OptiLock Potato Config/gameinfo.gi", 4, "3a7b171b10d85ae18adafcec90926e2967092496db4bd8b3973e04c1a70feda2"),
    new("sqooky-max-fps", "Sqooky's Max FPS", "Sqooky", OptimizationLock, OptimizationLockCommit, "maximumfps or minimum spec config and resources here/gameinfo.gi", 4, "1bd1c76af18e3a49335629e634da3e1a9422fe1db2ed6677c631baef221e6698"),
    new("optilock-ultra-potato", "OptiLock Ultra Potato", "dacooderr", OptiLock, OptiLockCommit, "OptiLock Ultra Potato Config/gameinfo.gi", 5, "ac46951a8d1ba878dd4ecd3f78588125094aa937342ecfdb00a03cab136baf02"),
    new("kaizu-min-spec", "Kaizuchaneru's Minimum Spec", "Kaizuchaneru", OptimizationLock, OptimizationLockCommit, "kaizuchanerus minimum spec/gameinfo.gi", 5, "d90c4cdc6cfec6d10d113f8b67164a6358127a73f8c04051d924ce85d5885724"),
];

const string FromManagers = "Deadlock Mod Manager f1fcf538, packages/perf-catalog/curated/gameplay.ts; Grimoire e3d60e9a, scripts/performance-presets.json";
const string FromFaq = "README de Sqooky/OptimizationLock, FAQ";
(ConVarClass Class, string Source, string Names)[] classes =
[
    (ConVarClass.Camera, FromManagers,
        """
        r_aspectratio citadel_camera_hero_fov default_fov viewmodel_fov citadel_camera_pitch_max citadel_camera_pitch_min citadel_camera_pitch_default
        citadel_camera_height citadel_camera_height_ceiling_distance citadel_camera_listening_offset citadel_camera_parrot_smoothing_rate
        citadel_camera_soft_collision citadel_camera_soft_collision_angle citadel_camera_wobble_disable citadel_camera_use_vmdl_flatten_horizontal
        citadel_camera_use_vmdl_flatten_vertical citadel_stuck_camera_trace_extra_length citadel_tightcamera_alternative citadel_melee_shake_amplitude
        citadel_melee_shake_duration citadel_shoot_forward_offset citadel_reduce_camera_shake cam_idealdelta cam_ideallag rpg_camera_yaw
        """),
    (ConVarClass.Vision, FromManagers,
        """
        citadel_player_outline_enemies citadel_trooper_outline_enabled citadel_trooper_friendly_glow_disabled citadel_trooper_glow_disabled
        citadel_player_glow_disabled citadel_boss_glow_disabled citadel_player_glow_from_teammate_vision_max_range cl_glow_brightness
        citadel_unit_status_allies_see_thru_walls citadel_unit_status_allies_see_thru_walls_max_distance citadel_unit_status_use_new
        citadel_unit_status_hide_names citadel_unit_status_use_v2 citadel_unit_status_use_v2_for_nonplayers citadel_unit_status_single_bar_mode
        citadel_unit_status_delta_decay_delay citadel_unit_status_delta_decay_rate citadel_unit_status_dpi citadel_unit_status_stamina_low_pips
        citadel_unit_status_recent_active_damage_time citadel_unit_status_hero_name_mode citadel_unit_status_healthbar_highlight_speed
        r_citadel_outlines r_citadel_npr_outlines r_citadel_npr_outlines_max_dist r_citadel_npr_force_solid_outline r_citadel_glow_health_bars
        r_citadel_selection_outline2_alpha r_citadel_selection_outline2_offset r_citadel_selection_outline2_width r_citadel_clip_sphere_min_opacity
        r_particle_timescale r_drawtracers r_drawtracers_firstperson r_drawviewmodel citadel_camera_see_distance_max
        citadel_damage_offscreen_indicator_disabled sv_hide_ent_in_pvs sv_force_transmit_players
        """),
    (ConVarClass.Development, FromManagers,
        """
        citadel_hideout_enable_testing_tools citadel_hideout_ball_show_juggle_count citadel_hideout_ball_show_juggle_fx movement_stats_debug_draw
        citadel_orb_debug_draw_state music_hideout_debug_enabled nav_edit_use_camera
        """),

    (ConVarClass.Vision, FromFaq + ": los edificios aparecen y desaparecen; Deadlock Mod Manager añade que también los jugadores lejanos", "r_farz r_mapextents"),
    (ConVarClass.Vision, FromFaq + ": a distancia no se ven las cajas ni las barras de vida de los soldados", "r_size_cull_threshold sc_fade_distance_scale_override"),
    (ConVarClass.Vision, FromFaq + ": no se ve el indicador de la definitiva de Doorman", "cl_ragdoll_limit"),
    (ConVarClass.Vision, FromFaq + ": no se ve el golpe contra el suelo de Lash (allí, r_drawdecals)", "r_drawdecals r_decals"),
    (ConVarClass.Vision, FromFaq + ": no se leen los textos del mundo, como los de las mejoras", "citadel_in_world_item_panel_dpi"),
    (ConVarClass.Vision, "Grimoire e3d60e9a, scripts/performance-presets.json: con un valor mínimo, el mapa queda casi negro desde la actualización del 13-10-2026", "r_lightmap_size"),
    (ConVarClass.Vision, "Grimoire e3d60e9a, scripts/performance-presets.json: apagado, falla el ataque secundario de Yamato", "citadel_per_weapon_per_surface_impact_effects"),
    (ConVarClass.Vision, "Deadlock Mod Manager f1fcf538, curated/convars.ts: si es muy corta, desaparecen las barras de vida de los soldados", "r_particle_max_draw_distance"),
    (ConVarClass.Vision, "Deadlock Mod Manager f1fcf538, curated/consensus.ts: sin niebla, cambia hasta dónde se ve", "fog_enable"),
    (ConVarClass.Vision, "Deadlock Mod Manager f1fcf538, curated/consensus.ts: qué jugadores y objetos cuentan como visibles",
        "citadel_use_pvs_for_players sv_pvs_max_distance sv_remove_ent_from_pvs"),

    (ConVarClass.Vision, "Ayuda del juego y nombre: cuánto duran o qué tamaño tienen las cifras y los avisos de daño",
        """
        citadel_damage_text_lifetime citadel_damage_text_lifetime_new citadel_damage_text_batching_window_ability citadel_damage_indicator_height
        citadel_damage_indicator_radius citadel_damage_indicator_width
        """),
    (ConVarClass.Vision, "Ayuda del juego: cuánto sigue a la vista la vida de un objetivo", "citadel_hud_objective_health_idle_timeout"),
    (ConVarClass.Vision, "Ayuda del juego y nombre: qué enseña el minimapa",
        "citadel_minimap_trooper_size citadel_show_old_neutral_camp_icons citadel_show_minimap_reveal_indicators"),
    (ConVarClass.Vision, "Deadlock Mod Manager f1fcf538, curated/convars.ts: es la opción de accesibilidad que reduce los destellos", "r_light_sensitivity_mode"),
    (ConVarClass.Development, "Ayuda del juego: la consola y dos pantallas de prueba", "con_enable citadel_show_survey citadel_test_ranked_summary"),
    (ConVarClass.Performance, "Nombre: son sombras del modelo en primera persona, no lo que se ve de él",
        """
        csm_viewmodel_farz csm_viewmodel_max_shadow_dist csm_viewmodel_max_visible_dist csm_viewmodel_nearz csm_viewmodel_shadows
        sparseshadowtree_disable_for_viewmodel sparseshadowtree_leaf_precision_viewmodel
        """),
];

var cameraNames = new Regex("camera|^cam_|fov|aspect|outline|glow|bright|viewmodel", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

var leftOut = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["mm_prefer_solo_only"] = "elige con quién te empareja el juego; no es rendimiento",
};

(ConVarCategory Category, string Pattern)[] categories =
[
    (ConVarCategory.Sound, "^snd_|^audio_|^dsp_|^dsd_|voice|sound"),
    (ConVarCategory.Interface, "^panorama|^v8_|^hud_|^cc_|minimap|dashboard|pano_world_blur|^citadel_(action|damage|enable_new_ping|hud|portrait|unit_status)"),
    (ConVarCategory.Shadows, "shadow|csm"),
    (ConVarCategory.Lighting, "fog|^lb_|^rtx_|(?<!high)light|cubemap|envmap|environment_map|rendersun|aoproxy|distancefield|multiscattering|plane_reflection|gpu_preview|ambient|pixelvisibility"),
    (ConVarCategory.Characters, "^anim_|^animgraph|^ik_|ragdoll|cloth|bone|hair|skeleton|skel_|morph|player_model|eye_|clientflex|rigid_animation|animated_hierarchy|npc_|gibs$"),
    (ConVarCategory.Effects, "particle|splash|impact|spark|blood|fasttemp|cloak|bullet|ssao|bloom|depth_?of_?field|antialias|upscal|fsr|^r_post|gamma|colcorrection|colorcorrection|tonemap|hdr"),
    (ConVarCategory.Textures, "texture|decal|material|shader|^mat_|^r_vma|^gpu_|^mem_level|memory_budget|video_preset|precache|curvature"),
    (ConVarCategory.Network, "^net_|^sv_(?!water)|^tv_|^rate$|^cl_(updaterate|interp|smooth|resend|tickpacket|clock|poll|pred|async_usercmd|usesockets|parallel_read)"),
    (ConVarCategory.World, "lod|cull|grass|clutter|wind|skybox|props|break|rope|zipline|portal|water|mesh|^vis_|^sc_|nearz"),
    (ConVarCategory.Processor, "^ai_|_ai_|^nav|thread|parallel|^engine_|^fps_max|frame_sync|cpu|^phys|^cl_|think|vulkan|sceneobject|vprof|pipeline_stats|prepass|priority_boost|async|spatial_partition"),
];

if (args is not [var inputFolder, .. { Length: <= 1 } rest])
{
    Console.Error.WriteLine("Uso: dotnet run tools/performance-catalog.cs -- <carpeta de entradas> [<archivo de salida>]");
    return 2;
}

try
{
    var output = rest is [var chosen] ? Path.GetFullPath(chosen)
        : Path.Join(RepositoryRoot(), "src", "FrogLock.Core", "Personalization", "Performance", "PerformanceCatalogData.g.cs");
    File.WriteAllText(output, Generate(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    Console.WriteLine($"Escrito {output}");
    return 0;
}
catch (InvalidDataException exception)
{
    Console.Error.WriteLine($"{exception.Message} No se ha escrito nada.");
    return 1;
}

string Generate()
{
    var history = dumps.Select(ReadDump).ToList();
    if (!history.Zip(history.Skip(1)).All(pair => pair.First.Version < pair.Second.Version))
    {
        throw new InvalidDataException("Los volcados no van de la versión más antigua a la más nueva.");
    }

    var stock = ReadGameInfo(Input($"{Game}/{dumps[^1].Commit}/game/citadel/gameinfo.gi", StockSha256), "el gameinfo.gi de serie");
    var facts = new Dictionary<string, ConVarFact>(StringComparer.OrdinalIgnoreCase);
    var entries = configs.Select(config => ReadConfig(config, stock, history, facts)).ToList();
    CheckOrder(entries);
    Report(entries, facts);
    return Source(history[^1].Version, entries, [.. facts.Values.OrderBy(fact => fact.Name, StringComparer.Ordinal)]);
}

Dump ReadDump(DumpPin pin)
{
    var text = Encoding.UTF8.GetString(Input($"{Game}/{pin.Commit}/DumpSource2/convars.txt", pin.Sha256));
    var version = Regex.Match(Encoding.UTF8.GetString(Input($"{Game}/{pin.Commit}/game/citadel/steam.inf", pin.VersionSha256)), @"^ClientVersion=(\d+)\s*$", RegexOptions.Multiline);
    if (!version.Success)
    {
        throw new InvalidDataException($"El steam.inf de {pin.Commit} no dice ClientVersion.");
    }

    var convars = new Dictionary<string, DumpedConVar>(StringComparer.OrdinalIgnoreCase);
    foreach (var line in text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0 && line[0] != '\t'))
    {
        var parts = Regex.Match(line, @"^(?<name>\S+) (?<value>.*?)(?: \((?<flags>[^()]*)\))?$");
        if (!parts.Success)
        {
            throw new InvalidDataException($"El volcado de la {version.Groups[1].Value} tiene una línea que no se entiende: «{line}».");
        }

        var flags = parts.Groups["flags"].Value;
        var convar = new DumpedConVar(parts.Groups["name"].Value, parts.Groups["value"].Value, Limit(flags, "min"), Limit(flags, "max"),
            flags.Split(' ').Contains(IgnoredFlag));
        if (!convars.TryAdd(convar.Name, convar) && convars[convar.Name] != convar)
        {
            throw new InvalidDataException($"El volcado de la {version.Groups[1].Value} tiene dos {convar.Name} distintos.");
        }
    }

    return new Dump(int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture), convars);
}

static decimal? Limit(string flags, string name) =>
    Regex.Match(flags, $@"(?:^|[ ,]){name}: (?<value>[^ ,]+)") is { Success: true } limit
        ? decimal.Parse(limit.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture)
        : null;

GameInfo ReadGameInfo(byte[] bytes, string what)
{
    if (!ConVarsDocument.TryParse(bytes, out var document, out var rejection))
    {
        throw new InvalidDataException($"ConVarsDocument no acepta {what}: {rejection}.");
    }

    var sections = new SectionReader(bytes);
    return sections.Run() is { } problem
        ? throw new InvalidDataException($"No se entiende {what}: {problem}.")
        : new GameInfo(document, sections.Engine, sections.Nested);
}

Entry ReadConfig(ConfigPin pin, GameInfo stock, List<Dump> history, Dictionary<string, ConVarFact> facts)
{
    var own = ReadGameInfo(Input($"{pin.Repository}/{pin.Commit}/{pin.Path}", pin.Sha256), pin.Name);
    var lines = own.ConVars.Outside.Where(entry => entry.Value is not null).ToList();
    var last = lines.GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(same => same.Key, same => same.Last(), StringComparer.OrdinalIgnoreCase);
    var notes = new List<string>();
    var values = new List<ConVarSetting>();
    var sameAsStock = 0;
    foreach (var line in lines.Where(line => ReferenceEquals(line, last[line.Name])))
    {
        if (leftOut.TryGetValue(line.Name, out var reason))
        {
            notes.Add($"fuera: {line.Name} {line.Value}: {reason}");
        }
        else if (!Counts(line))
        {
            notes.Add($"fuera: {line.Name} {line.Value}: lleva la condición {line.Condition}");
        }
        else if (!IsAccepted(line))
        {
            notes.Add($"fuera: «{line.Name}» «{line.Value}»: no cabe en una línea de ConVars");
        }
        else
        {
            var fact = facts.TryGetValue(line.Name, out var known) ? known : Fact(line, stock, history);
            if (Same(line.Value!, fact.Stock, fact.Kind))
            {
                sameAsStock++;
                continue;
            }

            facts[line.Name] = fact;
            values.Add(new ConVarSetting(fact.Name, line.Value!));
        }
    }

    foreach (var repeated in lines.GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).Where(same => same.Count() > 1))
    {
        notes.Add($"repetido: {repeated.Key} {string.Join(" | ", repeated.Select(entry => entry.Value))}");
    }

    foreach (var line in Missing(own.Nested, stock.Nested))
    {
        notes.Add($"fuera: {line.Path} {line.Value}: es un valor con apartados, que FrogLock no escribe");
    }

    if (!ConVarsDocument.TryParse(ConVarsPatcher.Apply(stock.ConVars, values).Bytes, out var written, out _)
        || written.Block is not { IsIntact: true } block || !block.Settings.SequenceEqual(values))
    {
        throw new InvalidDataException($"Los valores de {pin.Name} no se vuelven a leer iguales tras escribirlos.");
    }

    var config = new PerformanceConfig(pin.Id, pin.Name, pin.Author, pin.Repository, pin.Commit, pin.Path, "GPL-3.0", pin.Level, values,
        Missing(own.Engine, stock.Engine).Count);
    return new Entry(config, sameAsStock, notes);
}

static List<SectionLine> Missing(IReadOnlyList<SectionLine> own, IReadOnlyList<SectionLine> stock)
{
    var left = stock.Select(line => line with { Value = Plain(line.Value) }).ToList();
    return [.. own.Where(line => !left.Remove(line with { Value = Plain(line.Value) }))];
}

ConVarFact Fact(ConVarEntry line, GameInfo stock, List<Dump> history)
{
    var current = history[^1].ConVars.GetValueOrDefault(line.Name);
    var known = Enumerable.Reverse(history).Select(dump => dump.ConVars.GetValueOrDefault(line.Name)).FirstOrDefault(convar => convar is not null);
    var name = current?.Name ?? line.Name;
    var set = stock.ConVars.Outside.LastOrDefault(entry => Counts(entry) && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
    var status = current is null ? ConVarStatus.Gone : current.IsIgnored ? ConVarStatus.Ignored : ConVarStatus.Active;
    var type = ClassOf(name);
    return new ConVarFact(name, known is null ? ConVarKind.Unknown : KindOf(known.Value), set?.Value ?? current?.Value.Trim('"'), current?.Min, current?.Max,
        status, status == ConVarStatus.Ignored ? IgnoredSince(name, history) : null, type, CategoryOf(name, type));
}

static int? IgnoredSince(string name, List<Dump> history)
{
    var before = history.FindLastIndex(dump => dump.ConVars.GetValueOrDefault(name) is not { IsIgnored: true });
    return before < 0 ? null : history[before + 1].Version;
}

static ConVarKind KindOf(string value) => value switch
{
    "true" or "false" => ConVarKind.Switch,
    ['"', .., '"'] => ConVarKind.Text,
    ['[', .., ']'] => ConVarKind.Vector,
    _ when Number(value) is not null => ConVarKind.Number,
    _ => throw new InvalidDataException($"El volcado tiene un valor de un tipo que no se conoce: {value}."),
};

ConVarClass ClassOf(string name)
{
    var listed = classes.Where(entry => Words(entry.Names).Contains(name, StringComparer.OrdinalIgnoreCase)).Select(entry => entry.Class).ToList();
    return listed switch
    {
        [var only] => only,
        [] => cameraNames.IsMatch(name) ? ConVarClass.Camera : ConVarClass.Performance,
        _ => throw new InvalidDataException($"{name} está dos veces en la lista de clases."),
    };
}

ConVarCategory CategoryOf(string name, ConVarClass type) =>
    type is ConVarClass.Camera or ConVarClass.Vision ? ConVarCategory.Camera
        : categories.Where(rule => Regex.IsMatch(name, rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).Select(rule => rule.Category)
            .FirstOrDefault(ConVarCategory.Other);

static string[] Words(string names) => names.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

static decimal? Number(string value) =>
    decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

static string Plain(string value) =>
    value.ToLowerInvariant() switch
    {
        "true" => "1",
        "false" => "0",
        _ => Number(value) is { } number ? number.ToString("0.############################", CultureInfo.InvariantCulture) : value,
    };

static bool Same(string value, string? stock, ConVarKind kind) =>
    stock is not null && (kind == ConVarKind.Text ? value == stock : Plain(value) == Plain(stock));

static bool Counts(ConVarEntry line) => line.Condition is null;

static bool IsAccepted(ConVarEntry line)
{
    _ = ConVarsDocument.TryParse("GameInfo\n{\n\tConVars\n\t{\n\t}\n}\n"u8.ToArray(), out var empty, out _);
    try
    {
        ConVarsPatcher.Apply(empty!, [new ConVarSetting(line.Name, line.Value!)]);
        return true;
    }
    catch (ArgumentException)
    {
        return false;
    }
}

void CheckOrder(List<Entry> entries)
{
    var order = entries.Select(entry => (entry.Config.Level,
        Detail: Number(entry.Config.Values.FirstOrDefault(value => value.Name == DetailScale)?.Value ?? string.Empty)
            ?? throw new InvalidDataException($"{entry.Config.Name} no pone {DetailScale}, por el que se ordenan las de un mismo nivel."))).ToList();
    if (!order.SequenceEqual(order.OrderBy(config => config.Level).ThenByDescending(config => config.Detail)))
    {
        throw new InvalidDataException("Las configs no van de menos a más recorte.");
    }
}

void Report(List<Entry> entries, Dictionary<string, ConVarFact> facts)
{
    foreach (var (config, sameAsStock, notes) in entries)
    {
        var own = config.Values.Select(value => facts[value.Name]).ToList();
        int Count(Func<ConVarFact, bool> which) => own.Count(which);
        Console.WriteLine($"{config.Name}, de {config.Author}: nivel {config.Level}, {own.Count} valores, "
            + $"{Count(fact => fact is { Status: ConVarStatus.Active, Class: ConVarClass.Performance })} de rendimiento, "
            + $"{Count(fact => fact is { Status: ConVarStatus.Active, Class: ConVarClass.Camera })} de cámara, "
            + $"{Count(fact => fact is { Status: ConVarStatus.Active, Class: ConVarClass.Vision })} de visión, "
            + $"{Count(fact => fact is { Status: ConVarStatus.Active, Class: ConVarClass.Development })} de desarrollo, "
            + $"{Count(fact => fact.Status == ConVarStatus.Ignored)} ignorados, {Count(fact => fact.Status == ConVarStatus.Gone)} retirados, "
            + $"{config.EngineLines} del motor; {sameAsStock} iguales a los de serie");
        foreach (var note in notes)
        {
            Console.WriteLine($"    {note}");
        }
    }

    Console.WriteLine($"{facts.Count} convars.");
    foreach (var group in facts.Values.GroupBy(fact => fact.Category).OrderBy(group => group.Key))
    {
        Console.WriteLine($"  {group.Key}: {group.Count()}, {group.Count(fact => fact.Status == ConVarStatus.Active)} con efecto");
    }

    foreach (var since in facts.Values.Where(fact => fact.Status == ConVarStatus.Ignored).GroupBy(fact => fact.IgnoredSince).OrderBy(group => group.Key))
    {
        Console.WriteLine($"  Ignorados desde {since.Key?.ToString(CultureInfo.InvariantCulture) ?? "antes de lo que se puede mirar"}: {since.Count()}");
    }

    var listed = classes.SelectMany(entry => Words(entry.Names)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    List("Sin clase y con nombre de cámara, apagados hasta que alguien los mire", fact => fact.Class == ConVarClass.Camera && !listed.Contains(fact.Name));
    List("Sin grupo", fact => fact.Category == ConVarCategory.Other);

    void List(string title, Func<ConVarFact, bool> which) =>
        Console.WriteLine($"  {title}: {string.Join(", ", facts.Values.Where(which).Select(fact => fact.Name).Order(StringComparer.Ordinal).DefaultIfEmpty("ninguno"))}");
}

static string Source(int version, List<Entry> entries, List<ConVarFact> facts)
{
    var text = new StringBuilder();
    Line("// <auto-generated>");
    Line("// Lo escribe tools/performance-catalog.cs a partir de archivos públicos fijados por commit: no se edita a mano.");
    Line("// Los valores de las configs son de sus autores, con licencia GPL-3.0: THIRD-PARTY-LICENSES.md.");
    Line("// </auto-generated>");
    Line("#nullable enable");
    Line();
    Line("using FrogLock.Core.Deployment.ConVars;");
    Line();
    Line("namespace FrogLock.Core.Personalization.Performance;");
    Line();
    Line("/// <summary>Los datos de <see cref=\"PerformanceCatalog\"/>.</summary>");
    Line("internal static class PerformanceCatalogData");
    Line("{");
    Line($"    public const int GameVersion = {version.ToString(CultureInfo.InvariantCulture)};");
    Line();
    Line("    public static IReadOnlyList<PerformanceConfig> Configs { get; } =");
    Line("    [");
    foreach (var config in entries.Select(entry => entry.Config))
    {
        Line($"        new({Quoted(config.Id)}, {Quoted(config.Name)}, {Quoted(config.Author)}, {Quoted(config.Repository)}, {Quoted(config.Commit)},");
        Line($"            {Quoted(config.Path)}, {Quoted(config.License)}, {config.Level.ToString(CultureInfo.InvariantCulture)},");
        Line("            [");
        foreach (var value in config.Values)
        {
            Line($"                new({Quoted(value.Name)}, {Quoted(value.Value)}),");
        }

        Line($"            ], {config.EngineLines.ToString(CultureInfo.InvariantCulture)}),");
    }

    Line("    ];");
    Line();
    Line("    public static IReadOnlyList<ConVarFact> Facts { get; } =");
    Line("    [");
    foreach (var fact in facts)
    {
        Line($"        new({Quoted(fact.Name)}, ConVarKind.{fact.Kind}, {(fact.Stock is null ? "null" : Quoted(fact.Stock))}, {Decimal(fact.Min)}, {Decimal(fact.Max)}, "
            + $"ConVarStatus.{fact.Status}, {fact.IgnoredSince?.ToString(CultureInfo.InvariantCulture) ?? "null"}, ConVarClass.{fact.Class}, ConVarCategory.{fact.Category}),");
    }

    Line("    ];");
    Line("}");
    return text.ToString();

    void Line(string line = "") => text.Append(line).Append('\n');

    static string Decimal(decimal? value) => value is { } number ? number.ToString(CultureInfo.InvariantCulture) + "m" : "null";

    static string Quoted(string value) =>
        value.Any(char.IsControl) ? throw new InvalidDataException($"«{value}» lleva un carácter de control.")
            : $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}

byte[] Input(string path, string sha256)
{
    var file = Path.Join(inputFolder, path);
    if (!File.Exists(file))
    {
        throw new InvalidDataException($"Falta {path}. Descárgalo de https://raw.githubusercontent.com/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}");
    }

    var bytes = File.ReadAllBytes(file);
    return Convert.ToHexStringLower(SHA256.HashData(bytes)) == sha256 ? bytes
        : throw new InvalidDataException($"{path} no es el archivo fijado: su huella es otra.");
}

static string RepositoryRoot()
{
    var folder = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (folder is not null && !File.Exists(Path.Join(folder.FullName, "FrogLock.slnx")))
    {
        folder = folder.Parent;
    }

    return folder?.FullName ?? throw new InvalidDataException("Ejecútala desde la carpeta de FrogLock, o di el archivo de salida.");
}

internal sealed record DumpPin(string Commit, string Sha256, string VersionSha256);

internal sealed record ConfigPin(string Id, string Name, string Author, string Repository, string Commit, string Path, int Level, string Sha256);

internal sealed record Dump(int Version, IReadOnlyDictionary<string, DumpedConVar> ConVars);

internal sealed record DumpedConVar(string Name, string Value, decimal? Min, decimal? Max, bool IsIgnored);

internal sealed record GameInfo(ConVarsDocument ConVars, IReadOnlyList<SectionLine> Engine, IReadOnlyList<SectionLine> Nested);

internal sealed record SectionLine(string Path, string Value);

internal sealed record Entry(PerformanceConfig Config, int SameAsStock, IReadOnlyList<string> Notes);

internal sealed class SectionReader(ReadOnlyMemory<byte> bytes) : GameInfoDocument.Parser(bytes)
{
    private readonly List<string> _path = [];

    public List<SectionLine> Engine { get; } = [];

    public List<SectionLine> Nested { get; } = [];

    protected override GameInfoRejection? Mark(GameInfoDocument.Token comment) => null;

    protected override GameInfoRejection? EnterBlock(GameInfoDocument.Token key)
    {
        _path.Add(Text(key).ToLowerInvariant());
        return null;
    }

    protected override void LeaveBlock(GameInfoDocument.Role closed, GameInfoDocument.Token close) => _path.RemoveAt(_path.Count - 1);

    protected override void FinishPair(GameInfoDocument.Token key, GameInfoDocument.Token value, GameInfoDocument.Token? condition)
    {
        var target = _path switch
        {
            ["gameinfo", "convars", _, ..] => Nested,
            ["gameinfo", not ("convars" or "filesystem"), ..] => Engine,
            _ => null,
        };
        target?.Add(new SectionLine($"{string.Join('/', _path.Skip(1))}/{Text(key).ToLowerInvariant()}", Text(value)));
    }

    protected override GameInfoRejection? Finish() => null;

    private string Text(GameInfoDocument.Token token) => Encoding.UTF8.GetString(Source[token.ContentStart..token.ContentEnd]);
}
