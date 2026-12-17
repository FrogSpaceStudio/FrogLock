using System.Collections.Concurrent;

namespace FrogLock.Desktop.Features.Launch;

public sealed class LaunchRequests
{
    private readonly ConcurrentDictionary<Guid, byte> _keys = new();

    public string Keep(string mode)
    {
        var key = Guid.CreateVersion7();
        _keys[key] = 0;
        return $"{mode}:{key}";
    }

    public static string ModeOf(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var colon = input.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? input : input[..colon];
    }

    public bool Take(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var colon = input.IndexOf(':', StringComparison.Ordinal);
        return colon >= 0 && Guid.TryParse(input.AsSpan(colon + 1), out var key) && _keys.TryRemove(key, out _);
    }
}
