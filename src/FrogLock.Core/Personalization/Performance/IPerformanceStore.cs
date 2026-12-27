using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Performance;

public interface IPerformanceStore
{
    PerformanceChoice Find(Guid installationId);

    PerformanceChoice Find(WriteTransaction batch, Guid installationId);

    void Save(WriteTransaction batch, Guid installationId, ChosenConfig? config);
}

public sealed record PerformanceChoice(ChosenConfig? Config, bool HasAppliedBefore);

public sealed record ChosenConfig(string Id, string Commit, IReadOnlyList<ConVarChoice> Values)
{
    internal static ChosenConfig Of(PerformanceConfig config)
    {
        var contents = PerformanceContents.Of(config);
        var on = contents.Written.ToHashSet();
        var stored = on.Concat(contents.Optional).ToHashSet();
        return new ChosenConfig(config.Id, config.Commit,
            [.. config.Values.Where(stored.Contains).Select(value => new ConVarChoice(value.Name, value.Value, on.Contains(value)))]);
    }

    internal ChosenConfig Keeping(ChosenConfig previous) =>
        this with { Values = [.. Values.Select(value => previous.Find(value.Name) is { } stored ? value with { IsOn = stored.IsOn } : value)] };

    internal IReadOnlyList<ConVarChange> ChangesTo(PerformanceConfig config)
    {
        var today = Of(config);
        return [
            .. Values.Select(value => new ConVarChange(value.Name, value.Value, today.Find(value.Name)?.Value))
                .Where(change => change.After is null || !IsSame(change.Name, change.Before, change.After)),
            .. today.Values.Where(value => Find(value.Name) is null).Select(value => new ConVarChange(value.Name, null, value.Value)),
        ];

        static bool IsSame(string name, string? value, string? other) => PerformanceCatalog.Find(name)?.IsSame(value, other) ?? value == other;
    }

    private ConVarChoice? Find(string name) => Values.FirstOrDefault(value => string.Equals(value.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed record ConVarChange(string Name, string? Before, string? After);
