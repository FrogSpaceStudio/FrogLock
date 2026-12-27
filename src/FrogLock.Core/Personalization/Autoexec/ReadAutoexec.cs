using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Deployment.ConfigFiles;

namespace FrogLock.Core.Personalization.Autoexec;

public sealed class ReadAutoexec(IAutoexecStore store, IConfigFiles files)
{
    public AutoexecReading Execute(Guid installationId)
    {
        var content = files.Read(ConfigFile.Autoexec);
        var choices = store.Choices(installationId);
        if (!AutoexecBlock.TryRead(content, out var document, out var rejection))
        {
            return new AutoexecReading(rejection, content.Exists, choices, AutoexecBlockState.None, IsNoted: true, [], new HashSet<string>(), new HashSet<string>(), []);
        }

        var (start, end) = document.Block is null ? (document.Lines.Count, document.Lines.Count) : (document.OwnLines.Start.Value, document.OwnLines.End.Value);
        var hasBlock = store.HasBlock(installationId);
        var block = AutoexecBlock.StateOf(document, choices, hasBlock);
        return new AutoexecReading(
            null,
            content.Exists,
            choices,
            block,
            block switch
            {
                AutoexecBlockState.InPlace => hasBlock,
                AutoexecBlockState.None => !hasBlock,
                _ => true,
            },
            document.Outside,
            Repeated(document.Lines.Take(start)),
            Repeated(document.Lines.Skip(end)),
            [.. document.Lines.Select((line, index) => new AutoexecTextLine(line.Text, index >= start && index < end))]);

        HashSet<string> Repeated(IEnumerable<AutoexecLine> lines)
        {
            var active = lines.Select(line => line.Command).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            return choices.Where(choice => choice.IsOn && active.Contains(choice.Name)).Select(choice => choice.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }
}

public sealed record AutoexecReading(
    AutoexecRejection? Rejection,
    bool FileExists,
    IReadOnlyList<AutoexecChoice> Choices,
    AutoexecBlockState Block,
    bool IsNoted,
    IReadOnlyList<AutoexecSection> Outside,
    IReadOnlySet<string> RepeatedBefore,
    IReadOnlySet<string> RepeatedAfter,
    IReadOnlyList<AutoexecTextLine> Text);

public sealed record AutoexecTextLine(string Text, bool IsOurs);

public enum AutoexecBlockState
{
    None,

    InPlace,

    Pending,

    Edited,

    Missing,
}
