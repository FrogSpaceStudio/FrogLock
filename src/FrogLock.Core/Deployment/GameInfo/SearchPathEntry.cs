namespace FrogLock.Core.Deployment.GameInfo;

public sealed record SearchPathEntry(string Key, string Value, string? Condition, int Line)
{
    public bool IsActive => Condition is null;

    internal int Start { get; init; }

    internal int End { get; init; }
}
