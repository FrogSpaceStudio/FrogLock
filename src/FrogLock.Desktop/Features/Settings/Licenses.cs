using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public static class Licenses
{
    public const string License = "FrogLock.Licenses.LICENSE";

    public const string Notice = "FrogLock.Licenses.NOTICE";

    public const string ThirdParty = "FrogLock.Licenses.THIRD-PARTY-LICENSES.md";

    public static string Read(string name)
    {
        using var stream = typeof(Licenses).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException(Localized.Format(Strings.Settings_ThisBuildDoesNotInclude, name));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
