namespace FrogLock.Infrastructure.Http;

internal sealed class HostAllowlist
{
    private const string Number = "{n}";

    private const string AnyPort = ":*";

    private readonly HashSet<string> _hosts = new(StringComparer.Ordinal);

    private readonly HashSet<string> _anyPort = new(StringComparer.Ordinal);

    private readonly List<(string Prefix, string Suffix)> _numbered = [];

    public HostAllowlist(params IEnumerable<string> hosts)
    {
        foreach (var entry in hosts)
        {
            var anyPort = entry.EndsWith(AnyPort, StringComparison.Ordinal);
            var host = anyPort ? entry[..^AnyPort.Length] : entry;
            var at = host.IndexOf(Number, StringComparison.Ordinal);
            var example = at < 0 ? host : host.Replace(Number, "0", StringComparison.Ordinal);
            if (Uri.CheckHostName(example) is not (UriHostNameType.Dns or UriHostNameType.IPv4)
                || !Uri.TryCreate($"https://{example}/", UriKind.Absolute, out var uri)
                || (at >= 0 && (host.IndexOf(Number, at + 1, StringComparison.Ordinal) >= 0 || !host.All(char.IsAscii))))
            {
                throw new ArgumentException($"«{entry}» no es un nombre de host.", nameof(hosts));
            }

            if (at < 0)
            {
                _hosts.Add(uri.IdnHost);
                if (anyPort)
                {
                    _anyPort.Add(uri.IdnHost);
                }
            }
            else
            {
                _numbered.Add((host[..at].ToLowerInvariant(), host[(at + Number.Length)..].ToLowerInvariant()));
            }
        }

        if (_hosts.Count == 0 && _numbered.Count == 0)
        {
            throw new ArgumentException("La lista de hosts está vacía.", nameof(hosts));
        }
    }

    public string? Refusal(Uri uri) =>
        !uri.IsAbsoluteUri ? "la URL no es absoluta"
        : uri.Scheme != Uri.UriSchemeHttps ? $"solo se pide por HTTPS y la URL es {uri.Scheme}"
        : uri.UserInfo.Length > 0 ? "la URL lleva credenciales"
        : !uri.IsDefaultPort && !_anyPort.Contains(uri.IdnHost) ? $"solo se pide en el puerto por defecto y la URL usa el {uri.Port}"
        : !Listed(uri.IdnHost) ? $"{uri.IdnHost} no está en la lista de hosts"
        : null;

    private bool Listed(string host) =>
        _hosts.Contains(host) || _numbered.Exists(entry =>
            host.Length > entry.Prefix.Length + entry.Suffix.Length
            && host.StartsWith(entry.Prefix, StringComparison.Ordinal)
            && host.EndsWith(entry.Suffix, StringComparison.Ordinal)
            && host[entry.Prefix.Length..^entry.Suffix.Length] is { Length: >= 1 and <= 3 } digits
            && digits.All(char.IsAsciiDigit));
}
