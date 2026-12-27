using System.Globalization;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public static class AutoexecTexts
{
    public static (string Name, string What)? Of(string command) => command switch
    {
        "fps_max" => (Strings.AutoexecName_fps_max, Strings.AutoexecWhat_fps_max),
        "fps_max_ui" => (Strings.AutoexecName_fps_max_ui, Strings.AutoexecWhat_fps_max_ui),
        "engine_no_focus_sleep" => (Strings.AutoexecName_engine_no_focus_sleep, Strings.AutoexecWhat_engine_no_focus_sleep),
        "engine_low_latency_sleep_after_client_tick" => (Strings.AutoexecName_engine_low_latency_sleep_after_client_tick, Strings.AutoexecWhat_engine_low_latency_sleep_after_client_tick),
        "cl_showfps" => (Strings.AutoexecName_cl_showfps, Strings.AutoexecWhat_cl_showfps),
        "cl_hud_telemetry_frametime_show" => (Strings.AutoexecName_cl_hud_telemetry_frametime_show, Strings.AutoexecWhat_cl_hud_telemetry_frametime_show),
        "citadel_hint_system_disable" => (Strings.AutoexecName_citadel_hint_system_disable, Strings.AutoexecWhat_citadel_hint_system_disable),
        "citadel_always_show_active_hud_stats" => (Strings.AutoexecName_citadel_always_show_active_hud_stats, Strings.AutoexecWhat_citadel_always_show_active_hud_stats),
        "citadel_show_all_purchase_toasts" => (Strings.AutoexecName_citadel_show_all_purchase_toasts, Strings.AutoexecWhat_citadel_show_all_purchase_toasts),
        "citadel_show_active_slot_popup" => (Strings.AutoexecName_citadel_show_active_slot_popup, Strings.AutoexecWhat_citadel_show_active_slot_popup),
        "citadel_hide_replay_hud" => (Strings.AutoexecName_citadel_hide_replay_hud, Strings.AutoexecWhat_citadel_hide_replay_hud),
        "deadlock_disable_post_match_survey" => (Strings.AutoexecName_deadlock_disable_post_match_survey, Strings.AutoexecWhat_deadlock_disable_post_match_survey),
        "citadel_minimap_player_width" => (Strings.AutoexecName_citadel_minimap_player_width, Strings.AutoexecWhat_citadel_minimap_player_width),
        "citadel_minimap_local_player_width" => (Strings.AutoexecName_citadel_minimap_local_player_width, Strings.AutoexecWhat_citadel_minimap_local_player_width),
        "cl_auto_cursor_scale" => (Strings.AutoexecName_cl_auto_cursor_scale, Strings.AutoexecWhat_cl_auto_cursor_scale),
        "citadel_auto_queue_build" => (Strings.AutoexecName_citadel_auto_queue_build, Strings.AutoexecWhat_citadel_auto_queue_build),
        "cl_hud_telemetry_net_quality_graph_show" => (Strings.AutoexecName_cl_hud_telemetry_net_quality_graph_show, Strings.AutoexecWhat_cl_hud_telemetry_net_quality_graph_show),
        "cl_hud_telemetry_net_misdelivery_show" => (Strings.AutoexecName_cl_hud_telemetry_net_misdelivery_show, Strings.AutoexecWhat_cl_hud_telemetry_net_misdelivery_show),
        "rate" => (Strings.AutoexecName_rate, Strings.AutoexecWhat_rate),
        "volume" => (Strings.AutoexecName_volume, Strings.AutoexecWhat_volume),
        "snd_gamevolume" => (Strings.AutoexecName_snd_gamevolume, Strings.AutoexecWhat_snd_gamevolume),
        "snd_musicvolume" => (Strings.AutoexecName_snd_musicvolume, Strings.AutoexecWhat_snd_musicvolume),
        "snd_gamevoicevolume" => (Strings.AutoexecName_snd_gamevoicevolume, Strings.AutoexecWhat_snd_gamevoicevolume),
        "snd_voipvolume" => (Strings.AutoexecName_snd_voipvolume, Strings.AutoexecWhat_snd_voipvolume),
        "snd_mute_losefocus" => (Strings.AutoexecName_snd_mute_losefocus, Strings.AutoexecWhat_snd_mute_losefocus),
        "voice_modenable" => (Strings.AutoexecName_voice_modenable, Strings.AutoexecWhat_voice_modenable),
        "voice_vox" => (Strings.AutoexecName_voice_vox, Strings.AutoexecWhat_voice_vox),
        "zoom_sensitivity_ratio" => (Strings.AutoexecName_zoom_sensitivity_ratio, Strings.AutoexecWhat_zoom_sensitivity_ratio),
        "cl_citadel_zoom_is_toggle" => (Strings.AutoexecName_cl_citadel_zoom_is_toggle, Strings.AutoexecWhat_cl_citadel_zoom_is_toggle),
        "citadel_camera_hero_fov" => (Strings.AutoexecName_citadel_camera_hero_fov, Strings.AutoexecWhat_citadel_camera_hero_fov),
        "citadel_reduce_camera_shake" => (Strings.AutoexecName_citadel_reduce_camera_shake, Strings.AutoexecWhat_citadel_reduce_camera_shake),
        _ => null,
    };

    public static string Value(AutoexecCommand command, string value)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Kind switch
        {
            AutoexecSwitch either => value == either.On ? Strings.Config_Yes : Strings.Config_No,
            AutoexecOptions when command.Name == "cl_showfps" => value switch
            {
                "0" => Strings.Config_No,
                "1" => Strings.Config_Yes,
                "2" => Strings.Config_Smoothed,
                _ => Strings.Config_ServerTime,
            },
            AutoexecOptions => value switch
            {
                "0" => Strings.Config_Never,
                "1" => Strings.Config_WhenPoor,
                _ => Strings.Config_Always,
            },
            _ => Number(value),
        };
    }

    public static string Number(string value) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? Number(number) : value;

    public static string Stock(AutoexecCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var value = Value(command, command.Stock);
        return Localized.Format(Strings.Config_Stock, Unit(command) is { } unit ? $"{value} {unit}" : value);
    }

    public static string? Unit(AutoexecCommand command) => command?.Kind is AutoexecNumber number ? number.Unit switch
    {
        AutoexecUnit.Fps => Strings.Config_UnitFps,
        AutoexecUnit.Milliseconds => Strings.Config_UnitMilliseconds,
        AutoexecUnit.BytesPerSecond => Strings.Config_UnitBytesPerSecond,
        AutoexecUnit.Degrees => Strings.Config_UnitDegrees,
        _ => null,
    } : null;

    public static string Range(AutoexecCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Kind switch
        {
            AutoexecNumber number => Localized.Format(Strings.Config_Range, Number(number.Min), Number(number.Max)),
            AutoexecOptions options => Localized.Format(Strings.Config_Range, options.Values[0], options.Values[^1]),
            _ => Localized.Format(Strings.Config_Range, 0, 1),
        };
    }

    public static string Rejection(AutoexecRejection rejection) => rejection switch
    {
        AutoexecRejection.NotText => Strings.Config_NotText,
        AutoexecRejection.TooLarge => Strings.Config_TooLarge,
        AutoexecRejection.MarkersUnclear => Strings.Config_MarkersUnclear,
        _ => Strings.Config_Link,
    };

    public static string Owner(AutoexecOwner owner) => owner switch
    {
        AutoexecOwner.Grimoire => Localized.Format(Strings.Config_OutsideFrom, "Grimoire"),
        AutoexecOwner.DeadlockModManager => Localized.Format(Strings.Config_OutsideFrom, "Deadlock Mod Manager"),
        _ => Strings.Config_OutsideHand,
    };

    public static bool NeedsPermission(Capability config) =>
        config?.Reason is CapabilityReason.ConfigPending or CapabilityReason.SteamLibrariesUnknown;

    public static string Number(decimal value) => value.ToString("0.############################", CultureInfo.CurrentCulture);
}
