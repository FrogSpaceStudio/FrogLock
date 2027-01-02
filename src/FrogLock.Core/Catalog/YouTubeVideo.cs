using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FrogLock.Core.Catalog;

public sealed partial record YouTubeVideo(string Id)
{
    private static readonly string[] _hosts = ["youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "www.youtube-nocookie.com"];

    [JsonIgnore]
    public Uri Cover => new($"https://i.ytimg.com/vi/{Id}/hqdefault.jpg");

    [JsonIgnore]
    public Uri Page => new($"https://www.youtube.com/watch?v={Id}");

    [JsonIgnore]
    public Uri Player => new($"https://www.youtube-nocookie.com/embed/{Id}?autoplay=1&fs=0&playsinline=1&rel=0");

    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Es texto de un tercero que puede no ser una dirección.")]
    public static YouTubeVideo? Of(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var link) || (link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        var path = link.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = link.IdnHost switch
        {
            "youtu.be" => path is [var only] ? only : null,
            var host when _hosts.Contains(host, StringComparer.Ordinal) => path switch
            {
                ["watch"] => link.Query.TrimStart('?').Split('&').FirstOrDefault(pair => pair.StartsWith("v=", StringComparison.Ordinal))?[2..],
                ["embed" or "shorts" or "live" or "v", var named] => named,
                _ => null,
            },
            _ => null,
        };
        return id is not null && Identifier().IsMatch(id) ? new YouTubeVideo(id) : null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
