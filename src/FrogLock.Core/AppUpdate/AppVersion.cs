using System.Globalization;

namespace FrogLock.Core.AppUpdate;

public sealed class AppVersion
{
    private readonly int[] _core;
    private readonly string[] _prerelease;

    private AppVersion(int[] core, string[] prerelease, string text)
    {
        _core = core;
        _prerelease = prerelease;
        Text = text;
    }

    public string Text { get; }

    public static AppVersion? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 64)
        {
            return null;
        }

        var plus = text.IndexOf('+', StringComparison.Ordinal);
        var withoutBuild = plus < 0 ? text : text[..plus];
        var dash = withoutBuild.IndexOf('-', StringComparison.Ordinal);
        var coreText = dash < 0 ? withoutBuild : withoutBuild[..dash];
        var parts = coreText.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        var core = new int[3];
        for (var i = 0; i < 3; i++)
        {
            if (!IsNumber(parts[i]) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out core[i]))
            {
                return null;
            }
        }

        string[] prerelease = [];
        if (dash >= 0)
        {
            prerelease = withoutBuild[(dash + 1)..].Split('.');
            if (prerelease.Any(identifier => identifier.Length == 0 || !identifier.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            {
                return null;
            }
        }

        return new AppVersion(core, prerelease, withoutBuild);
    }

    public bool IsNewerThan(AppVersion other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return CompareTo(other) > 0;
    }

    private int CompareTo(AppVersion other)
    {
        for (var i = 0; i < 3; i++)
        {
            var byCore = _core[i].CompareTo(other._core[i]);
            if (byCore != 0)
            {
                return byCore;
            }
        }

        if (_prerelease.Length == 0 || other._prerelease.Length == 0)
        {
            return _prerelease.Length == other._prerelease.Length ? 0 : _prerelease.Length == 0 ? 1 : -1;
        }

        for (var i = 0; i < Math.Min(_prerelease.Length, other._prerelease.Length); i++)
        {
            var byIdentifier = CompareIdentifier(_prerelease[i], other._prerelease[i]);
            if (byIdentifier != 0)
            {
                return byIdentifier;
            }
        }

        return _prerelease.Length.CompareTo(other._prerelease.Length);
    }

    public override string ToString() => Text;

    private static int CompareIdentifier(string left, string right)
    {
        var leftNumber = IsNumber(left);
        var rightNumber = IsNumber(right);
        if (leftNumber && rightNumber)
        {
            return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);
        }

        return leftNumber ? -1 : rightNumber ? 1 : string.CompareOrdinal(left, right);
    }

    private static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit) && (text.Length == 1 || text[0] != '0');
}
