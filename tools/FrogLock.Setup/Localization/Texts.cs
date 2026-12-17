using System.Globalization;
using System.Resources;

namespace FrogLock.Setup.Localization;

internal sealed class Texts(CultureInfo culture)
{
    private static readonly ResourceManager _resources = new("FrogLock.Setup.Localization.Strings", typeof(Texts).Assembly);

    public static IReadOnlyList<Language> Languages { get; } = [new("es", "Español"), new("en", "English")];

    public CultureInfo Culture { get; } = culture;

    public string WindowTitle => Get(nameof(WindowTitle));

    public string Language => Get(nameof(Language));

    public string Close => Get(nameof(Close));

    public string Installed => Get(nameof(Installed));

    public string ThisPackage => Get(nameof(ThisPackage));

    public string Folder => Get(nameof(Folder));

    public string NoPackageNote => Get(nameof(NoPackageNote));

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

    public static Language For(CultureInfo culture) =>
        Languages.FirstOrDefault(language => language.Code == culture.TwoLetterISOLanguageName) ?? Languages.Single(language => language.Code == "en");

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
