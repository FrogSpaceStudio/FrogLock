namespace FrogLock.Core.Personalization.Autoexec;

public static class AutoexecValues
{
    public static string? Normalize(AutoexecCommand command, string input)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(input);
        var text = input.Trim();
        return command.Kind switch
        {
            AutoexecSwitch either => text.ToUpperInvariant() switch
            {
                "TRUE" or "1" => either.On,
                "FALSE" or "0" => either.Off,
                _ => null,
            },
            AutoexecNumber number => InRange(number, text),
            AutoexecOptions options => options.Values.Contains(text) ? text : null,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, null),
        };
    }

    private static string? InRange(AutoexecNumber number, string text) =>
        DecimalText.TryRead(text, out var value) && value >= number.Min && value <= number.Max && (!decimal.IsInteger(number.Step) || decimal.IsInteger(value))
            ? DecimalText.Write(value)
            : null;
}
