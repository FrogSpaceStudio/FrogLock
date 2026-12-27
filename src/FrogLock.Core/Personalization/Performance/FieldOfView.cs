using System.Diagnostics.CodeAnalysis;

namespace FrogLock.Core.Personalization.Performance;

public static class FieldOfView
{
    public const string Name = "r_aspectratio";

    public const decimal Min = 1.3m;
    public const decimal Max = 4m;

    public const decimal Step = 0.05m;

    public const string Suggested = "2.2";

    public static bool TryRead(string input, [NotNullWhen(true)] out string? value, [NotNullWhen(false)] out FieldOfViewProblem? problem)
    {
        ArgumentNullException.ThrowIfNull(input);
        problem = !DecimalText.TryRead(input.Trim(), out var number) ? FieldOfViewProblem.NotANumber
            : number is < Min or > Max ? FieldOfViewProblem.OutOfRange
            : null;
        value = problem is null ? DecimalText.Write(number) : null;
        return problem is null;
    }
}

public enum FieldOfViewProblem
{
    NotANumber,

    OutOfRange,

    SetElsewhere,
}
