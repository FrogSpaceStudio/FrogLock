using FrogLock.Core.Common;

namespace FrogLock.Core.Personalization.Autoexec;

public sealed class EditAutoexec(IAutoexecStore store, IWriteBatch writes)
{
    public async Task<IReadOnlyList<AutoexecChoice>> ExecuteAsync(Guid installationId, AutoexecOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        order = Checked(order);
        return await writes.ExecuteAsync(batch =>
        {
            var before = store.Choices(batch, installationId);
            var after = before.ToList();
            Apply(after, order);
            if (!after.SequenceEqual(before))
            {
                store.Save(batch, installationId, after);
            }

            return after;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static AutoexecOrder Checked(AutoexecOrder order) => order switch
    {
        TurnOn on => AutoexecBlock.Read(new AutoexecChoice(on.Name, on.Value, IsOn: true).Line) is { } choice && AutoexecBlock.IsNamed(choice, on.Name)
            ? new TurnOn(choice.Name, choice.Value)
            : throw new ArgumentException($"«{on.Name}» no admite «{on.Value}».", nameof(order)),
        SetValue set => Checked(new TurnOn(set.Name, set.Value)) is TurnOn on ? new SetValue(on.Name, on.Value) : order,
        Forget forget when AutoexecCatalog.Find(forget.Name) is not null =>
            throw new ArgumentException($"«{forget.Name}» es de la biblioteca: se apaga, no se quita.", nameof(order)),
        _ => order,
    };

    private static void Apply(List<AutoexecChoice> choices, AutoexecOrder order)
    {
        switch (order)
        {
            case TurnOn on:
                AutoexecBlock.Put(choices, new AutoexecChoice(on.Name, on.Value, IsOn: true));
                break;
            case SetValue set:
                AutoexecBlock.Put(choices, new AutoexecChoice(set.Name, set.Value, choices.Exists(choice => choice.IsOn && AutoexecBlock.IsNamed(choice, set.Name))));
                break;
            case TurnOff off:
                TurnOff(choices, choice => AutoexecBlock.IsNamed(choice, off.Name));
                break;
            case TurnAllOff:
                TurnOff(choices, _ => true);
                break;
            case Forget forget:
                choices.RemoveAll(choice => AutoexecBlock.IsNamed(choice, forget.Name));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(order), order, null);
        }
    }

    private static void TurnOff(List<AutoexecChoice> choices, Predicate<AutoexecChoice> which)
    {
        for (var i = 0; i < choices.Count; i++)
        {
            choices[i] = which(choices[i]) ? choices[i] with { IsOn = false } : choices[i];
        }
    }
}

public abstract record AutoexecOrder;

public sealed record TurnOn(string Name, string Value) : AutoexecOrder;

public sealed record SetValue(string Name, string Value) : AutoexecOrder;

public sealed record TurnOff(string Name) : AutoexecOrder;

public sealed record Forget(string Name) : AutoexecOrder;

public sealed record TurnAllOff : AutoexecOrder;
