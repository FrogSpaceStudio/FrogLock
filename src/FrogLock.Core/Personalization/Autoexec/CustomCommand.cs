using System.Text.RegularExpressions;

namespace FrogLock.Core.Personalization.Autoexec;

public static partial class CustomCommand
{
    private const int MaxValueLength = 256;

    private static readonly HashSet<string> _unsupported = new(StringComparer.OrdinalIgnoreCase)
    {
        "exec", "execifexists", "bind", "unbind", "unbindall", "alias", "map", "connect", "quit", "exit",
    };

    public static CustomCommandProblem TryParse(string text, out AutoexecChoice? choice)
    {
        ArgumentNullException.ThrowIfNull(text);
        choice = null;
        text = text.Trim();
        if (text.Length == 0)
        {
            return CustomCommandProblem.Empty;
        }

        var blank = text.AsSpan().IndexOfAny(' ', '\t');
        if (_unsupported.Contains(blank < 0 ? text : text[..blank]))
        {
            return CustomCommandProblem.Unsupported;
        }

        if (Pattern().Match(text) is not { Success: true } match || text.Contains("//", StringComparison.Ordinal) || text.Any(IsNeverPartOfAValue))
        {
            return CustomCommandProblem.NotOneCommand;
        }

        var name = match.Groups["name"].Value;
        var value = match.Groups["value"].Value;
        if (value.Length > MaxValueLength)
        {
            return CustomCommandProblem.NotOneCommand;
        }

        choice = new AutoexecChoice(name, value, IsOn: true);
        return CustomCommandProblem.None;
    }

    private static bool IsNeverPartOfAValue(char character) => character == ';' || (char.IsControl(character) && character != '\t');

    [GeneratedRegex("""^(?<name>[A-Za-z_][A-Za-z0-9_.]*)[ \t]+(?:"(?<value>[^"\t]*)"|(?<value>[^"\s]+))\z""", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

public enum CustomCommandProblem
{
    None,

    Empty,

    NotOneCommand,

    Unsupported,
}

public sealed record AutoexecChoice(string Name, string Value, bool IsOn)
{
    public string Line => Value.Length == 0 || Value.Any(char.IsWhiteSpace) ? $"{Name} \"{Value}\"" : $"{Name} {Value}";
}
