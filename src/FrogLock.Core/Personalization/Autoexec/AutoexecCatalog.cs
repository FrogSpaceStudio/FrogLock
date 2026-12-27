namespace FrogLock.Core.Personalization.Autoexec;

public static class AutoexecCatalog
{
    public const int CheckedWith = 6947;

    private static readonly AutoexecSwitch _switch = new("true", "false");
    private static readonly AutoexecNumber _fps = new(0, 1000, 1, AutoexecUnit.Fps);
    private static readonly AutoexecNumber _volume = new(0, 1, 0.05m);
    private static readonly AutoexecOptions _telemetry = new(["0", "1", "2"]);

    public static IReadOnlyList<AutoexecCommand> All { get; } =
    [
        new("fps_max", AutoexecCategory.Performance, _fps, "240", "400", GameRemembers: true),
        new("fps_max_ui", AutoexecCategory.Performance, _fps, "60", "120", GameRemembers: true),
        new("engine_no_focus_sleep", AutoexecCategory.Performance, new AutoexecNumber(0, 100, 1, AutoexecUnit.Milliseconds), "0", "20", GameRemembers: true),
        new("engine_low_latency_sleep_after_client_tick", AutoexecCategory.Performance, _switch, "true", "false", GameRemembers: false),

        new("cl_showfps", AutoexecCategory.Interface, new AutoexecOptions(["0", "1", "2", "3"]), "1", "0", GameRemembers: false),
        new("cl_hud_telemetry_frametime_show", AutoexecCategory.Interface, _telemetry, "2", "1", GameRemembers: true),
        new("citadel_hint_system_disable", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: false),
        new("citadel_always_show_active_hud_stats", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: true),
        new("citadel_show_all_purchase_toasts", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: true),
        new("citadel_show_active_slot_popup", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: true),
        new("citadel_hide_replay_hud", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: false),
        new("deadlock_disable_post_match_survey", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: true),
        new("citadel_minimap_player_width", AutoexecCategory.Interface, new AutoexecNumber(3, 15, 0.5m), "8", "7", GameRemembers: false),
        new("citadel_minimap_local_player_width", AutoexecCategory.Interface, new AutoexecNumber(5, 25, 0.5m), "14", "12", GameRemembers: false),
        new("cl_auto_cursor_scale", AutoexecCategory.Interface, _switch, "false", "true", GameRemembers: true),
        new("citadel_auto_queue_build", AutoexecCategory.Interface, _switch, "true", "false", GameRemembers: true),

        new("cl_hud_telemetry_net_quality_graph_show", AutoexecCategory.Network, _telemetry, "1", "0", GameRemembers: true),
        new("cl_hud_telemetry_net_misdelivery_show", AutoexecCategory.Network, _telemetry, "2", "1", GameRemembers: true),
        new("rate", AutoexecCategory.Network, new AutoexecNumber(133_120, 1_000_000, 1, AutoexecUnit.BytesPerSecond), "1000000", "786432", GameRemembers: true),

        new("volume", AutoexecCategory.Sound, _volume, "0.5", "1", GameRemembers: true),
        new("snd_gamevolume", AutoexecCategory.Sound, _volume, "0.8", "1", GameRemembers: true),
        new("snd_musicvolume", AutoexecCategory.Sound, _volume, "0", "1", GameRemembers: true),
        new("snd_gamevoicevolume", AutoexecCategory.Sound, _volume, "0.5", "1", GameRemembers: true),
        new("snd_voipvolume", AutoexecCategory.Sound, new AutoexecNumber(0, 2, 0.05m), "1.5", "1", GameRemembers: true),
        new("snd_mute_losefocus", AutoexecCategory.Sound, _switch, "false", "true", GameRemembers: true),
        new("voice_modenable", AutoexecCategory.Sound, _switch, "false", "true", GameRemembers: true),
        new("voice_vox", AutoexecCategory.Sound, new AutoexecSwitch("1", "0"), "1", "0", GameRemembers: true),

        new("zoom_sensitivity_ratio", AutoexecCategory.Mouse, new AutoexecNumber(0.01m, 3, 0.01m), "0.82", "1", GameRemembers: true),
        new("cl_citadel_zoom_is_toggle", AutoexecCategory.Mouse, _switch, "true", "false", GameRemembers: true),

        new("citadel_camera_hero_fov", AutoexecCategory.Camera, new AutoexecNumber(75, 90, 1, AutoexecUnit.Degrees), "90", "90", GameRemembers: true),
        new("citadel_reduce_camera_shake", AutoexecCategory.Camera, _switch, "true", "false", GameRemembers: true),
    ];

    public static AutoexecCommand? Find(string name) =>
        All.FirstOrDefault(command => string.Equals(command.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed record AutoexecCommand(string Name, AutoexecCategory Category, AutoexecValueKind Kind, string Suggested, string Stock, bool GameRemembers);

public enum AutoexecCategory
{
    Performance,
    Interface,
    Network,
    Sound,
    Mouse,
    Camera,
}

public abstract record AutoexecValueKind;

public sealed record AutoexecSwitch(string On, string Off) : AutoexecValueKind;

public sealed record AutoexecNumber(decimal Min, decimal Max, decimal Step, AutoexecUnit Unit = AutoexecUnit.None) : AutoexecValueKind;

public sealed record AutoexecOptions(IReadOnlyList<string> Values) : AutoexecValueKind;

public enum AutoexecUnit
{
    None,
    Fps,
    Milliseconds,
    BytesPerSecond,
    Degrees,
}
