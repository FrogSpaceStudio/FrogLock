using System.Collections.Frozen;
using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Core.Personalization.Performance;

public static class EngineSettings
{
    public static IReadOnlyList<EngineSetting> Menu { get; } =
    [
        new(FieldOfView.Name, EngineGroup.Camera, "2", "2.25", "2.5"),
        new("citadel_camera_wobble_disable", EngineGroup.Camera, "true"),
        new("citadel_melee_shake_amplitude", EngineGroup.Camera, "0.275", "0"),
        new("lb_enable_shadow_casting", EngineGroup.Shadows, "false"),
        new("csm_max_visible_dist", EngineGroup.Shadows, "3000", "1000", "0"),
        new("lb_dynamic_shadow_resolution_base", EngineGroup.Shadows, "512", "256", "128"),
        new("r_rendersun", EngineGroup.Lighting, "false"),
        new("r_citadel_disable_particle_lights", EngineGroup.Lighting, "true"),
        new("r_particle_max_detail_level", EngineGroup.Lighting, "2", "1", "0"),
        new("fx_drawmetalspark", EngineGroup.Lighting, "false"),
        new("r_light_flickering_enabled", EngineGroup.Lighting, "false"),
        new("r_light_sensitivity_mode", EngineGroup.Lighting, "true"),
        new("cl_show_splashes", EngineGroup.Lighting, "false"),
        new("violence_hblood", EngineGroup.Combat, "false"),
        new("violence_ablood", EngineGroup.Combat, "false"),
        new("violence_hgibs", EngineGroup.Combat, "false"),
        new("violence_agibs", EngineGroup.Combat, "false"),
        new("cl_ragdoll_limit", EngineGroup.Combat, "10", "5", "0"),
        new("citadel_death_ragdoll_duration", EngineGroup.Combat, "2", "0"),
        new("cl_impacteffects", EngineGroup.Combat, "false"),
        new("r_decals", EngineGroup.Combat, "512", "128", "0"),
        new("r_texture_stream_max_resolution", EngineGroup.Textures, "2048", "1024", "512"),
        new("r_texturefilteringquality", EngineGroup.Textures, "0", "3", "5"),
        new("r_texture_pool_size", EngineGroup.Textures, "1024", "512", "256"),
        new("r_grass_quality", EngineGroup.World, "0", "1", "3"),
        new("sc_clutter_enable", EngineGroup.World, "false"),
        new("r_world_wind_strength", EngineGroup.World, "20", "0"),
        new("r_render_hair", EngineGroup.World, "false"),
        new("r_drawropes", EngineGroup.World, "false"),
        new("r_draw3dskybox", EngineGroup.World, "false"),
        new("func_break_max_pieces", EngineGroup.World, "5", "0"),
        new("citadel_npc_disable_cockroaches", EngineGroup.World, "true"),
        new("panorama_disable_blur", EngineGroup.Menus, "true"),
        new("panorama_allow_transitions", EngineGroup.Menus, "false"),
        new("panorama_disable_box_shadow", EngineGroup.Menus, "true"),
        new("minimap_update_rate_hz", EngineGroup.Menus, "20", "10"),
    ];

    public static IReadOnlyList<EngineSetting> Advanced { get; } =
    [
        .. PerformanceCatalog.Configs.SelectMany(config => config.Values)
            .GroupBy(value => value.Name, StringComparer.OrdinalIgnoreCase)
            .Where(values => PerformanceCatalog.Find(values.Key) is { Status: ConVarStatus.Active } && !Menu.Any(setting => IsSameName(setting.Name, values.Key)))
            .Select(values => new EngineSetting(PerformanceCatalog.Find(values.Key)!, [.. values.Select(value => value.Value)]))
            .OrderBy(setting => setting.Fact.Category).ThenBy(setting => setting.Name, StringComparer.Ordinal),
    ];

    public static IReadOnlyList<EngineSetting> All { get; } = [.. Menu, .. Advanced];

    private static readonly FrozenDictionary<string, EngineSetting> _byName = All.ToFrozenDictionary(setting => setting.Name, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlySet<string> VideoMenu { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "r_citadel_shadow_quality", "r_citadel_fog_quality", "r_citadel_ssao_quality", "r_depth_of_field", "r_effects_bloom",
    };

    public static EngineSetting? Find(string name) => _byName.GetValueOrDefault(name);

    internal static IEnumerable<ConVarChoice> InBlockOrder(IEnumerable<ConVarChoice> choices)
    {
        var chosen = choices.ToDictionary(choice => choice.Name, StringComparer.OrdinalIgnoreCase);
        return All.Skip(1).Append(All[0]).Select(setting => chosen.GetValueOrDefault(setting.Name)).OfType<ConVarChoice>();
    }

    private static bool IsSameName(string name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);
}

public sealed record EngineSetting
{
    internal EngineSetting(string name, EngineGroup group, params IReadOnlyList<string> values) =>
        (Name, Group, Values, Fact) = (name, group, values, PerformanceCatalog.Find(name)!);

    internal EngineSetting(ConVarFact fact, IEnumerable<string> used)
    {
        (Name, Fact) = (fact.Name, fact);
        List<string> values = [];
        foreach (var value in used.Where(value => Accepts(value) && !fact.IsStock(value) && !values.Exists(known => fact.IsSame(known, value))))
        {
            values.Add(value);
        }

        Values = [.. values.OrderByDescending(fact.NumberOf)];
    }

    public string Name { get; }

    public EngineGroup? Group { get; }

    public IReadOnlyList<string> Values { get; }

    public ConVarFact Fact { get; }

    public bool Accepts(string value) => Name == FieldOfView.Name ? FieldOfView.TryRead(value, out _, out _)
        : ConVarsPatcher.Accepts(new ConVarSetting(Name, value)) && Fact.Reads(value);

    public (decimal Min, decimal Max) Range => Name == FieldOfView.Name ? (FieldOfView.Min, FieldOfView.Max)
        : (Known(Fact.Min ?? int.MinValue).Min(), Known(Fact.Max ?? int.MaxValue).Max());

    public string? Read(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = input.Trim();
        var isNegative = text.StartsWith('-');
        if (!DecimalText.TryRead(isNegative ? text[1..] : text, out var number))
        {
            return null;
        }

        number = isNegative ? -number : number;
        return number >= Range.Min && number <= Range.Max ? DecimalText.Write(number) : null;
    }

    private IEnumerable<decimal> Known(decimal declared) => Values.Append(Fact.Stock).Select(Fact.NumberOf).OfType<decimal>().Append(declared);
}

public enum EngineGroup
{
    Camera,
    Shadows,

    Lighting,

    Combat,
    Textures,

    World,
    Menus,
}
