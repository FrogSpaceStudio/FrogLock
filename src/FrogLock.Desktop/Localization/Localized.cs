using System.Globalization;
using FrogLock.Core.Settings;

namespace FrogLock.Desktop.Localization;

internal static class Localized
{
    private static readonly Dictionary<AppLanguage, CultureInfo> _cultures = new()
    {
        [AppLanguage.English] = CultureInfo.GetCultureInfo("en-US"),
        [AppLanguage.Spanish] = CultureInfo.GetCultureInfo("es-ES"),
        [AppLanguage.ChineseSimplified] = CultureInfo.GetCultureInfo("zh-CN"),
        [AppLanguage.Russian] = CultureInfo.GetCultureInfo("ru-RU"),
        [AppLanguage.PortugueseBrazil] = CultureInfo.GetCultureInfo("pt-BR"),
        [AppLanguage.German] = CultureInfo.GetCultureInfo("de-DE"),
        [AppLanguage.French] = CultureInfo.GetCultureInfo("fr-FR"),
        [AppLanguage.Polish] = CultureInfo.GetCultureInfo("pl-PL"),
        [AppLanguage.Turkish] = CultureInfo.GetCultureInfo("tr-TR"),
        [AppLanguage.Japanese] = CultureInfo.GetCultureInfo("ja-JP"),
        [AppLanguage.Korean] = CultureInfo.GetCultureInfo("ko-KR"),
        [AppLanguage.Ukrainian] = CultureInfo.GetCultureInfo("uk-UA"),
    };

    public static CultureInfo CultureOf(AppLanguage language) => _cultures[language];

    public static void Use(AppLanguage language)
    {
        var culture = CultureOf(language);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public static string Format(string format, params ReadOnlySpan<object?> args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
