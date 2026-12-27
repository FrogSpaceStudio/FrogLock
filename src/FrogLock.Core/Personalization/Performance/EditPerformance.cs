using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Performance;

public sealed class EditPerformance(IPerformanceStore store, IWriteBatch writes, Func<string, PerformanceConfig?> find)
{
    public Task<ChosenConfig?> ExecuteAsync(Guid installationId, PerformanceOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var applied = order is ApplyConfig { Id: var id }
            ? ChosenConfig.Of(find(id) ?? throw new ArgumentException($"There is no config {id} in the catalogue.", nameof(order))) : null;
        return writes.ExecuteAsync(batch =>
        {
            var current = store.Find(batch, installationId).Config;
            var next = order switch
            {
                ApplyConfig => current?.Id == applied!.Id ? applied.Keeping(current) : applied,
                TurnConfigValues turn => current is null ? null : current with { Values = Turned(current.Values, turn) },
                RemoveConfig => null,
                _ => throw new ArgumentOutOfRangeException(nameof(order), order, null),
            };

            if (next is not null || current is not null)
            {
                store.Save(batch, installationId, next);
            }

            return next;
        }, cancellationToken);
    }

    private static List<ConVarChoice> Turned(IReadOnlyList<ConVarChoice> values, TurnConfigValues turn)
    {
        var names = turn.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. values.Select(value => names.Contains(value.Name) ? value with { IsOn = turn.IsOn } : value)];
    }
}

public abstract record PerformanceOrder;

public sealed record ApplyConfig(string Id) : PerformanceOrder;

public sealed record RemoveConfig : PerformanceOrder;

public sealed record TurnConfigValues(IReadOnlyList<string> Names, bool IsOn) : PerformanceOrder;

public enum PerformanceProblem
{
    SetElsewhere,
}
