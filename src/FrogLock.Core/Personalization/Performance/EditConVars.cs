using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Performance;

public sealed class EditConVars(IConVarStore store, IWriteBatch writes)
{
    public async Task ExecuteAsync(Guid installationId, IReadOnlyList<SettingOrder> orders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orders);
        List<(EngineSetting Setting, string? Value)> asked = [];
        foreach (var (name, value) in orders)
        {
            if (EngineSettings.Find(name) is not { } setting || setting.Name == FieldOfView.Name || (value is not null && !setting.Accepts(value)))
            {
                throw new ArgumentException($"FrogLock no escribe «{name}» con «{value}» desde Motor.", nameof(orders));
            }

            asked.Add((setting, value));
        }

        await writes.ExecuteAsync(batch =>
        {
            foreach (var (setting, value) in asked)
            {
                var before = store.Find(batch, installationId, setting.Name);
                store.Save(batch, installationId, new ConVarChoice(setting.Name, value ?? before?.Value ?? setting.Values[0], IsOn: value is not null));
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConVarChoice?> ExecuteAsync(Guid installationId, FieldOfViewOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        string? value = null;
        if (order.Value is { } input && !FieldOfView.TryRead(input, out value, out var problem))
        {
            throw new ArgumentException($"«{input}» no es un campo de visión: {problem}.", nameof(order));
        }

        return await writes.ExecuteAsync(batch =>
        {
            var before = store.Find(batch, installationId, FieldOfView.Name);
            if (before is null && order.OnlyIfChosen)
            {
                return null;
            }

            var after = order.ByHand is { } line ? Over(line, before, order.IsOn, value)
                : new ConVarChoice(FieldOfView.Name, value ?? before?.Value ?? FieldOfView.Suggested, order.IsOn ?? before?.IsOn ?? false) { Replaces = before?.Replaces };
            if (after != before)
            {
                store.Save(batch, installationId, after);
            }

            return after;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static ConVarChoice Over(string line, ConVarChoice? before, bool? isOn, string? value)
    {
        var replacing = before?.Replaces == line ? before : null;
        var theirs = FieldOfView.TryRead(line, out var read, out _) ? read : null;
        var chosen = value ?? replacing?.Value ?? theirs ?? before?.Value ?? FieldOfView.Suggested;
        return (isOn ?? replacing?.IsOn ?? true) switch
        {
            true when chosen == theirs => new ConVarChoice(FieldOfView.Name, chosen, IsOn: false),
            var on => new ConVarChoice(FieldOfView.Name, chosen, on) { Replaces = line },
        };
    }
}

public sealed record SettingOrder(string Name, string? Value);

public sealed record FieldOfViewOrder(bool? IsOn = null, string? Value = null, bool OnlyIfChosen = false)
{
    public string? ByHand { get; init; }
}
