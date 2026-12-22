using System.Globalization;

namespace FrogLock.Core.Settings;

public static class SettingsRegistry
{
    public static Setting<AppLanguage> Language { get; } = Choice(
        "language", AppLanguage.English, requiresRestart: true,
        (AppLanguage.English, "en"), (AppLanguage.Spanish, "es"), (AppLanguage.ChineseSimplified, "zh-Hans"),
        (AppLanguage.Russian, "ru"), (AppLanguage.PortugueseBrazil, "pt-BR"), (AppLanguage.German, "de"),
        (AppLanguage.French, "fr"), (AppLanguage.Polish, "pl"), (AppLanguage.Turkish, "tr"), (AppLanguage.Japanese, "ja"),
        (AppLanguage.Korean, "ko"), (AppLanguage.Ukrainian, "uk"));

    public static Setting<string> DataRoot { get; } = new(
        "dataRoot", "", requiresRestart: true, parse: text => IsDataRoot(text) ? text : "", format: path => IsDataRoot(path) ? path : null);

    public static Setting<AdultContentPolicy> AdultContent { get; } = Choice(
        "adultContent", AdultContentPolicy.Hide, requiresRestart: false,
        (AdultContentPolicy.Hide, "hide"), (AdultContentPolicy.Blur, "blur"), (AdultContentPolicy.Show, "show"));

    public static Setting<ThemePreference> Theme { get; } = Choice(
        "theme", ThemePreference.System, requiresRestart: false,
        (ThemePreference.System, "system"), (ThemePreference.Dark, "dark"), (ThemePreference.Light, "light"));

    public static Setting<TextSize> TextSize { get; } = Choice(
        "textSize", Settings.TextSize.Normal, requiresRestart: false,
        (Settings.TextSize.Normal, "100"), (Settings.TextSize.Large, "115"), (Settings.TextSize.Larger, "130"));

    public static Setting<ContrastPreference> Contrast { get; } = Choice(
        "contrast", ContrastPreference.System, requiresRestart: false,
        (ContrastPreference.System, "system"), (ContrastPreference.High, "high"));

    public static Setting<MotionPreference> Motion { get; } = Choice(
        "motion", MotionPreference.Full, requiresRestart: false,
        (MotionPreference.Full, "full"), (MotionPreference.Reduced, "reduced"));

    public static Setting<CloseBehavior> Closing { get; } = Choice(
        "closing", CloseBehavior.KeepInBackground, requiresRestart: false,
        (CloseBehavior.KeepInBackground, "background"), (CloseBehavior.Quit, "quit"));

    public static Setting<bool> WritePermissionAnswered { get; } = new(
        "writePermissionAnswered", false, requiresRestart: false, parse: text => text == "yes", format: answered => answered ? "yes" : "no");

    public static Setting<bool> LoadsAlone { get; } = new(
        "loadsAlone", false, requiresRestart: false, parse: text => text == "yes", format: alone => alone ? "yes" : "no");

    public static Setting<long> AppUpdateSequence { get; } = new(
        "appUpdateSequence", 0L, requiresRestart: false,
        parse: text => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) ? sequence : 0L,
        format: sequence => sequence >= 0 ? sequence.ToString(CultureInfo.InvariantCulture) : null);

    public static Setting<string> AppUpdateRevokedKeys { get; } = new(
        "appUpdateRevokedKeys", "", requiresRestart: false, parse: text => text, format: text => text);

    public static Setting<long> StatsAccount { get; } = new(
        "statsAccount", 0L, requiresRestart: false,
        parse: text => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var account) && account <= uint.MaxValue ? account : 0L,
        format: account => account is >= 0 and <= uint.MaxValue ? account.ToString(CultureInfo.InvariantCulture) : null);

    private static Setting<T> Choice<T>(string key, T defaultValue, bool requiresRestart, params (T Value, string Text)[] choices)
        where T : struct, Enum =>
        new(key, defaultValue, requiresRestart,
            parse: text => Array.Find(choices, choice => choice.Text == text) is { Text: not null } found ? found.Value : defaultValue,
            format: value => Array.Find(choices, choice => EqualityComparer<T>.Default.Equals(choice.Value, value)).Text);

    private static bool IsDataRoot(string path) =>
        path.Length == 0 || (Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal));
}

public enum AppLanguage
{
    English,
    Spanish,
    ChineseSimplified,
    Russian,
    PortugueseBrazil,
    German,
    French,
    Polish,
    Turkish,
    Japanese,
    Korean,
    Ukrainian,
}

public enum ThemePreference
{
    System,
    Dark,
    Light,
}

public enum TextSize
{
    Normal,

    Large,

    Larger,
}

public enum ContrastPreference
{
    System,

    High,
}

public enum MotionPreference
{
    Full,

    Reduced,
}

public enum CloseBehavior
{
    KeepInBackground,

    Quit,
}

public enum AdultContentPolicy
{
    Hide,

    Blur,

    Show,
}
