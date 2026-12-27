using System.Diagnostics.CodeAnalysis;
using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Deployment.ConfigFiles;

namespace FrogLock.Core.Personalization.Autoexec;

internal static class AutoexecBlock
{
    public static bool TryRead(
        ConfigFileContent content,
        [NotNullWhen(true)] out AutoexecDocument? document,
        [NotNullWhen(false)] out AutoexecRejection? rejection)
    {
        document = null;
        rejection = content switch
        {
            { IsLink: true } => AutoexecRejection.Link,
            { TooLarge: true } => AutoexecRejection.TooLarge,
            _ => null,
        };
        return rejection is null && AutoexecDocument.TryParse(content.Bytes, out document, out rejection);
    }

    public static AutoexecBlockState StateOf(AutoexecDocument document, IReadOnlyList<AutoexecChoice> choices, bool hasBlock)
    {
        var lines = LinesOf(choices);
        return document.Block switch
        {
            null when lines.Count == 0 => AutoexecBlockState.None,
            null => hasBlock ? AutoexecBlockState.Missing : AutoexecBlockState.Pending,
            { IsIntact: false } => AutoexecBlockState.Edited,
            { } block when block.Lines.Select(line => line.Text).SequenceEqual(lines, StringComparer.Ordinal) => AutoexecBlockState.InPlace,
            _ => hasBlock ? AutoexecBlockState.Pending : AutoexecBlockState.Edited,
        };
    }

    public static List<string> LinesOf(IReadOnlyList<AutoexecChoice> choices)
    {
        var on = choices.Where(choice => choice.IsOn).ToList();
        var ordered = AutoexecCatalog.All
            .SelectMany(command => on.Where(choice => IsNamed(choice, command.Name)))
            .Concat(on.Where(choice => AutoexecCatalog.Find(choice.Name) is null));
        return [.. ordered.Select(choice => choice.Line)];
    }

    public static AutoexecChoice? Read(string line)
    {
        if (CustomCommand.TryParse(line, out var choice) != CustomCommandProblem.None)
        {
            return null;
        }

        return AutoexecCatalog.Find(choice!.Name) is not { } command ? choice
            : AutoexecValues.Normalize(command, choice.Value) is { } value ? choice with { Name = command.Name, Value = value }
            : null;
    }

    public static List<AutoexecChoice> Adopt(AutoexecOwnBlock? block, IReadOnlyList<AutoexecChoice> choices)
    {
        var adopted = choices.Select(choice => choice with { IsOn = false }).ToList();
        foreach (var choice in (block?.Lines ?? []).Select(line => Read(line.Text)).OfType<AutoexecChoice>())
        {
            Put(adopted, choice);
        }

        return adopted;
    }

    public static void Put(List<AutoexecChoice> choices, AutoexecChoice choice)
    {
        var index = choices.FindIndex(other => IsNamed(other, choice.Name));
        if (index < 0)
        {
            choices.Add(choice);
        }
        else
        {
            choices[index] = choice;
        }
    }

    public static bool IsNamed(AutoexecChoice choice, string name) => string.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase);
}
