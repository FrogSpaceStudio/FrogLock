using System.Text.RegularExpressions;

namespace FrogLock.Infrastructure.Platform;

internal sealed partial class Redactor
{
    private readonly Regex? _profile;

    public Redactor(string userProfile)
    {
        var segments = userProfile.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape).ToArray();
        _profile = segments.Length < 2
            ? null
            : new Regex(string.Join(@"[\\/]+", segments) + "(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static Redactor ForCurrentUser() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify));

    public string Redact(string text)
    {
        text = UrlQuery().Replace(text, "$1?[consulta]");
        text = AuthorizationScheme().Replace(text, "$1 [token]");
        text = Jwt().Replace(text, "[token]");
        text = SecretValue().Replace(text, "${key}${separator}[redactado]");
        text = Email().Replace(text, "[correo]");
        text = SteamId64().Replace(text, "[steamid]");
        if (_profile is not null)
        {
            text = _profile.Replace(text, "%USERPROFILE%");
        }

        return OtherProfile().Replace(text, @"$1Users\[usuario]");
    }

    [GeneratedRegex(@"\b([a-z][a-z0-9+.\-]*://[^\s?#""'<>]*)\?[^\s#""'<>]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlQuery();

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationScheme();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]{4,}\.[A-Za-z0-9_\-]{4,}\.[A-Za-z0-9_\-]*", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(
        @"(?<key>(?<![A-Za-z0-9])(?:access[_\-]?token|refresh[_\-]?token|id[_\-]?token|token|api[_\-]?key|client[_\-]?secret|secret|password|passwd|pwd|session[_\-]?id|cookie|private[_\-]?code|share[_\-]?code|invite[_\-]?code))(?<separator>""?\s*[:=]\s*""?)(?!\[)[^\s""'&;,<>]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretValue();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"\b7656119\d{10}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SteamId64();

    [GeneratedRegex(@"\b([A-Z]:[\\/]+)Users[\\/]+(?!\[usuario\])[^\\/\r\n""'<>|:*?]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherProfile();
}
