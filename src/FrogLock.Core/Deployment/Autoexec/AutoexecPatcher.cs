using System.Text;

namespace FrogLock.Core.Deployment.Autoexec;

public static class AutoexecPatcher
{
    internal const string MarkerPrefix = "froglock-autoexec/";
    internal const string BeginMarkerText = MarkerPrefix + "1 begin";
    internal const string EndMarkerText = MarkerPrefix + "1 end";
    internal const string AddedLineEndFlag = "+eol";
    internal const int FingerprintLength = 16;

    public static AutoexecPatch Apply(AutoexecDocument document, IReadOnlyList<string> lines, Predicate<AutoexecLine>? release = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines)
        {
            if (line.AsSpan().ContainsAny('\r', '\n', '\0'))
            {
                throw new ArgumentException($"«{line}» no es una línea de texto.", nameof(lines));
            }
        }

        var text = document.Bytes.Span;
        var released = Released(document, release);
        var before = text[..(document.Span?.Start ?? text.Length)];
        var after = text[(document.Span?.End ?? text.Length)..];

        var added = released.Length > 0 ? default : before[^(document.Span?.AddedLineEnd ?? 0)..];
        byte[] result;
        if (lines.Count == 0)
        {
            result = [.. after.IsEmpty ? before[..^added.Length] : before, .. released, .. after];
        }
        else
        {
            var eol = added.IsEmpty ? FirstLineEnd(text) : added;
            var missing = before.Length > AutoexecDocument.StartAfterBom(before) && !before.EndsWith("\n"u8);
            var block = BlockText(lines, Encoding.ASCII.GetString(eol), ownsLineEnd: missing || !added.IsEmpty);
            result = [.. before, .. missing ? eol : default, .. released, .. block, .. after];
        }

        return new AutoexecPatch(result, !result.AsSpan().SequenceEqual(text));
    }

    internal static string Fingerprint(ReadOnlySpan<byte> joinedLines) => CanonicalHash.Of(joinedLines)[..FingerprintLength];

    private static byte[] Released(AutoexecDocument document, Predicate<AutoexecLine>? release)
    {
        if (release is null || document.Block is not { } block || document.Span is not { } span)
        {
            return [];
        }

        var released = new List<byte>();
        for (var i = 0; i < block.Lines.Count; i++)
        {
            if (release(block.Lines[i]))
            {
                released.AddRange(document.Bytes.Span[span.Lines[i].Start..span.Lines[i].Next]);
            }
        }

        return [.. released];
    }

    private static byte[] BlockText(IReadOnlyList<string> lines, string eol, bool ownsLineEnd)
    {
        var fingerprint = Fingerprint(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        var block = new StringBuilder().Append("// ").Append(BeginMarkerText).Append(' ').Append(fingerprint);
        block.Append(ownsLineEnd ? $" {AddedLineEndFlag}" : string.Empty).Append(eol);
        foreach (var line in lines)
        {
            block.Append(line).Append(eol);
        }

        return Encoding.UTF8.GetBytes(block.Append("// ").Append(EndMarkerText).Append(eol).ToString());
    }

    private static ReadOnlySpan<byte> FirstLineEnd(ReadOnlySpan<byte> text)
    {
        var newline = text.IndexOf((byte)'\n');
        return newline < 0 || (newline > 0 && text[newline - 1] == (byte)'\r') ? "\r\n"u8 : "\n"u8;
    }
}

public sealed record AutoexecPatch(byte[] Bytes, bool Changed);
