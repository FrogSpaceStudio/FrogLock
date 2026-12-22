using System.Globalization;
using System.Resources;

namespace FrogLock.Setup.Localization;

internal sealed class Texts(CultureInfo culture)
{
    private static readonly ResourceManager _resources = new("FrogLock.Setup.Localization.Strings", typeof(Texts).Assembly);

    public static IReadOnlyList<Language> Languages { get; } =
    [
        new("en", "English"), new("es", "Español"), new("zh-Hans", "简体中文"), new("ru", "Русский"),
        new("pt-BR", "Português (Brasil)"), new("de", "Deutsch"), new("fr", "Français"), new("pl", "Polski"),
        new("tr", "Türkçe"), new("ja", "日本語"), new("ko", "한국어"), new("uk", "Українська"),
    ];

    public CultureInfo Culture { get; } = culture;

    public string WindowTitle => Get(nameof(WindowTitle));

    public string Language => Get(nameof(Language));

    public string Close => Get(nameof(Close));

    public string Installed => Get(nameof(Installed));

    public string ThisPackage => Get(nameof(ThisPackage));

    public string Folder => Get(nameof(Folder));

    public string NoPackageNote => Get(nameof(NoPackageNote));

    public string ConsentHeading => Get(nameof(ConsentHeading));

    public string ConsentGame => Get(nameof(ConsentGame));

    public string ConsentNetwork => Get(nameof(ConsentNetwork));

    public string ConsentSettings => Get(nameof(ConsentSettings));

    public string Cancel => Get(nameof(Cancel));

    public string OpenFrogLock => Get(nameof(OpenFrogLock));

    public string Retry => Get(nameof(Retry));

    public string UninstallAnyway => Get(nameof(UninstallAnyway));

    public string ActionUninstall => Get(nameof(ActionUninstall));

    public string ConfirmHeading => Get(nameof(ConfirmHeading));

    public string ModsHeading => Get(nameof(ModsHeading));

    public string ModsBody => Get(nameof(ModsBody));

    public string ModsUnknownHeading => Get(nameof(ModsUnknownHeading));

    public string ModsUnknownBody => Get(nameof(ModsUnknownBody));

    public string FailedHeading => Get(nameof(FailedHeading));

    public static Language For(CultureInfo culture)
    {
        for (var current = culture; !Equals(current, CultureInfo.InvariantCulture); current = current.Parent)
        {
            if (Languages.FirstOrDefault(language => string.Equals(language.Code, current.Name, StringComparison.OrdinalIgnoreCase)) is { } exact)
            {
                return exact;
            }
        }

        return Languages.FirstOrDefault(language => language.Culture.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName) ?? Languages[0];
    }

    public string Get(string key) =>
        _resources.GetString(key, Culture) ?? throw new InvalidOperationException($"Falta el texto {key} en Localization/Strings.resx.");

    public string Format(string key, params object[] arguments) => string.Format(Culture, Get(key), arguments);

    public string Refusal(Refusal reason, IReadOnlyList<object> arguments) => Format($"Refusal_{reason}", [.. arguments]);
}

internal sealed record Language(string Code, string Name)
{
    public CultureInfo Culture => CultureInfo.GetCultureInfo(Code);

    public override string ToString() => Name;
}
