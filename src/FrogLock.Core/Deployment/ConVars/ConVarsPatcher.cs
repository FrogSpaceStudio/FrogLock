using System.Text;
using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment.ConVars;

public static class ConVarsPatcher
{
    internal const string MarkerPrefix = "froglock-convars/";
    internal const string BeginMarkerText = MarkerPrefix + "1 begin";
    internal const string EndMarkerText = MarkerPrefix + "1 end";

    internal static ReadOnlySpan<byte> Whitespace => " \t\r\n\v\f"u8;

    public static ConVarsPatch Apply(ConVarsDocument document, IReadOnlyList<ConVarSetting> settings, ConVarSetting? takeOver = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var setting in settings)
        {
            if (!Accepts(setting))
            {
                throw new ArgumentException($"«{setting.Name}» «{setting.Value}» no es una línea de ConVars.", nameof(settings));
            }
        }

        var current = takeOver is null ? document : TakenOver(document, takeOver);
        var text = current.Bytes.Span;
        byte[] result;
        if (current.Span is { } own)
        {
            result = settings.Count == 0
                ? [.. text[..(own.Start - own.AddedLineEnd)], .. text[own.End..]]
                : [.. text[..own.Start], .. BlockText(settings, own.Indent, own.Eol, own.AddedLineEnd > 0), .. text[own.End..]];
        }
        else
        {
            result = settings.Count == 0 ? text.ToArray() : WithNewBlock(text, PlaceOf(current), settings);
        }

        return new ConVarsPatch(result, !result.AsSpan().SequenceEqual(document.Bytes.Span));
    }

    internal static bool Accepts(ConVarSetting setting) => IsName(setting.Name) && IsValue(setting.Value);

    internal static bool IsLine(ConVarEntry entry, ConVarSetting line) =>
        entry is { Owner: ConVarsOwner.File, Value: { } value } && value == line.Value && string.Equals(entry.Name, line.Name, StringComparison.OrdinalIgnoreCase);

    internal static byte[] BlockText(IReadOnlyList<ConVarSetting> settings, string indent, string eol, bool ownsLineEnd)
    {
        var fingerprint = AutoexecPatcher.Fingerprint(Encoding.UTF8.GetBytes(string.Join('\n', settings.Select(setting => $"{setting.Name} {setting.Value}"))));
        var block = new StringBuilder().Append(indent).Append("// ").Append(BeginMarkerText).Append(' ').Append(fingerprint);
        block.Append(ownsLineEnd ? $" {AutoexecPatcher.AddedLineEndFlag}" : string.Empty).Append(eol);
        foreach (var setting in settings)
        {
            block.Append(indent).Append('"').Append(setting.Name).Append("\"\t\"").Append(setting.Value).Append('"').Append(eol);
        }

        return Encoding.UTF8.GetBytes(block.Append(indent).Append("// ").Append(EndMarkerText).Append(eol).ToString());
    }

    private static int PlaceOf(ConVarsDocument document) => document.Close;

    private static byte[] WithNewBlock(ReadOnlySpan<byte> text, int place, IReadOnlyList<ConVarSetting> settings)
    {
        var (indent, eol) = GameInfoPatcher.LineStyle(text, text[..place].TrimEnd(Whitespace).Length - 1);
        var line = text[..place].LastIndexOf((byte)'\n') + 1;
        return text[line..place].ContainsAnyExcept((byte)' ', (byte)'\t')
            ? [.. text[..place], .. Encoding.ASCII.GetBytes(eol), .. BlockText(settings, indent, eol, ownsLineEnd: true), .. text[place..]]
            : [.. text[..line], .. BlockText(settings, indent, eol, ownsLineEnd: false), .. text[line..]];
    }

    private static ConVarsDocument TakenOver(ConVarsDocument document, ConVarSetting line)
    {
        var text = document.Bytes.Span;
        var result = new List<byte>(text.Length);
        var position = 0;
        for (var i = 0; i < document.Outside.Count; i++)
        {
            if (!IsLine(document.Outside[i], line))
            {
                continue;
            }

            var span = document.OutsideSpans[i];
            var start = position + text[position..span.Start].TrimEnd(" \t\r\v\f"u8).Length;
            var end = span.End + text[span.End..].IndexOfAnyExcept(" \t\r\v\f"u8);
            if (text[end] == (byte)'\n' && (start == 0 ? position == 0 : text[start - 1] == (byte)'\n'))
            {
                result.AddRange(text[position..start]);
                position = document.Span is { AddedLineEnd: > 0 } own && own.Start == end + 1 ? own.Start - own.AddedLineEnd : end + 1;
                continue;
            }

            result.AddRange(text[position..span.Start]);
            result.AddRange(Whitespace.Contains(text[span.Start - 1]) ? default : " "u8);
            position = span.End;
        }

        if (position == 0)
        {
            return document;
        }

        result.AddRange(text[position..]);
        return ConVarsDocument.TryRead(result.ToArray(), out var taken, out var rejection) ? taken
            : throw new InvalidOperationException($"ConVars no se vuelve a leer tras quitar una línea: {rejection}.");
    }

    private static bool IsName(string name) =>
        name.Length > 0 && !char.IsAsciiDigit(name[0]) && name[0] != '.' && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.');

    private static bool IsValue(string value) =>
        !value.Contains("//", StringComparison.Ordinal) && !value.EndsWith('\\') && !value.Any(c => c is '"' or '{' or '}' || char.IsControl(c));
}

public sealed record ConVarsPatch(byte[] Bytes, bool Changed);
