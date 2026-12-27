using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

namespace FrogLock.Core.Deployment.Autoexec;

public sealed class AutoexecDocument
{
    public const int MaxBytes = 4 << 20;

    private const string Blanks = " \t";

    private static readonly (AutoexecOwner Owner, string Opening, string Closing)[] _foreignMarkers =
    [
        (AutoexecOwner.Grimoire, "// === AUTOEXEC COMMANDS (Mod Manager) ===", "// === END COMMANDS ==="),
        (AutoexecOwner.Grimoire, "// === CROSSHAIR SETTINGS (Mod Manager) ===", "// === END CROSSHAIR ==="),
        (AutoexecOwner.DeadlockModManager, "// === Deadlock Mod Manager - Crosshair Settings (DO NOT EDIT) ===", "// === End Crosshair Settings ==="),
        (AutoexecOwner.DeadlockModManager, "// === Deadlock Mod Manager - Map Command (DO NOT EDIT) ===", "// === End Map Command ==="),
    ];

    private AutoexecDocument(
        ReadOnlyMemory<byte> bytes, IReadOnlyList<AutoexecLine> lines, IReadOnlyList<AutoexecSection> outside, Range ownLines, AutoexecOwnBlock? block, BlockSpan? span)
    {
        Bytes = bytes;
        Lines = lines;
        OwnLines = ownLines;
        Outside = outside;
        Block = block;
        Span = span;
    }

    public ReadOnlyMemory<byte> Bytes { get; }

    public IReadOnlyList<AutoexecLine> Lines { get; }

    public Range OwnLines { get; }

    public IReadOnlyList<AutoexecSection> Outside { get; }

    public AutoexecOwnBlock? Block { get; }

    internal BlockSpan? Span { get; }

    public static bool TryParse(
        ReadOnlyMemory<byte> bytes,
        [NotNullWhen(true)] out AutoexecDocument? document,
        [NotNullWhen(false)] out AutoexecRejection? rejection)
    {
        document = null;
        var text = bytes.Span;
        if (text.Length > MaxBytes)
        {
            rejection = AutoexecRejection.TooLarge;
            return false;
        }

        if (text.Contains((byte)0))
        {
            rejection = AutoexecRejection.NotText;
            return false;
        }

        var spans = Split(text);
        var lines = new List<AutoexecLine>(spans.Count);
        foreach (var span in spans)
        {
            lines.Add(Line(text[span.Start..span.End]));
        }

        if (!TryFindMarkers(lines, out var markers))
        {
            rejection = AutoexecRejection.MarkersUnclear;
            return false;
        }

        rejection = null;
        if (markers is not { } own)
        {
            document = new AutoexecDocument(bytes, lines, Sections(lines), default, null, null);
            return true;
        }

        var inside = spans[(own.Opening + 1)..own.Closing];
        document = new AutoexecDocument(
            bytes,
            lines,
            Sections([.. lines[..own.Opening], .. lines[(own.Closing + 1)..]]),
            own.Opening..(own.Closing + 1),
            new AutoexecOwnBlock(lines[(own.Opening + 1)..own.Closing], IsIntact(text, own.Fields, inside)),
            new BlockSpan(spans[own.Opening].Start, spans[own.Closing].Next, AddedLineEnd(text, own.Fields, spans[own.Opening]), inside));
        return true;
    }

    internal static int StartAfterBom(ReadOnlySpan<byte> text) => text.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;

    private static List<LineSpan> Split(ReadOnlySpan<byte> text)
    {
        var lines = new List<LineSpan>();
        for (var start = StartAfterBom(text); start < text.Length; start = lines[^1].Next)
        {
            var length = text[start..].IndexOf((byte)'\n');
            var end = length < 0 ? text.Length : start + length;
            lines.Add(new LineSpan(start, length > 0 && text[end - 1] == (byte)'\r' ? end - 1 : end, length < 0 ? end : end + 1));
        }

        return lines;
    }

    private static AutoexecLine Line(ReadOnlySpan<byte> bytes)
    {
        var text = (Utf8.IsValid(bytes) ? Encoding.UTF8 : Encoding.Latin1).GetString(bytes);
        return new AutoexecLine(text, CommandOf(text));
    }

    private static string? CommandOf(string line)
    {
        var quoted = false;
        var end = 0;
        for (; end < line.Length && (quoted || !line.AsSpan(end).StartsWith("//")); end++)
        {
            if (line[end] == ';' && !quoted)
            {
                return null;
            }

            quoted ^= line[end] == '"';
        }

        var start = 0;
        while (start < end && line[start] <= ' ')
        {
            start++;
        }

        quoted = start < end && line[start] == '"';
        start += quoted ? 1 : 0;
        var length = 0;
        while (start + length < end && line[start + length] != '"' && (quoted || line[start + length] > ' '))
        {
            length++;
        }

        return length == 0 ? null : line.Substring(start, length).ToLowerInvariant();
    }

    private static bool TryFindMarkers(List<AutoexecLine> lines, out (int Opening, int Closing, string Fields)? markers)
    {
        markers = null;
        var opening = -1;
        var fields = string.Empty;
        for (var i = 0; i < lines.Count; i++)
        {
            var text = lines[i].Text.AsSpan().Trim(Blanks);
            if (!text.StartsWith("//") || !text[2..].TrimStart(Blanks).StartsWith(AutoexecPatcher.MarkerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            text = text[2..].TrimStart(Blanks);
            if (markers is null && opening >= 0 && text.Equals(AutoexecPatcher.EndMarkerText, StringComparison.OrdinalIgnoreCase))
            {
                markers = (opening, i, fields);
            }
            else if (opening < 0 && text.StartsWith(AutoexecPatcher.BeginMarkerText, StringComparison.OrdinalIgnoreCase)
                && IsOurs(text[AutoexecPatcher.BeginMarkerText.Length..].ToString()))
            {
                opening = i;
                fields = text[AutoexecPatcher.BeginMarkerText.Length..].ToString();
            }
            else
            {
                return false;
            }
        }

        return opening < 0 || markers is not null;
    }

    private static bool IsOurs(string fields)
    {
        if (fields.Length > 0 && !Blanks.Contains(fields[0], StringComparison.Ordinal))
        {
            return false;
        }

        var parts = fields.Split([.. Blanks], StringSplitOptions.RemoveEmptyEntries);
        parts = parts is [.., AutoexecPatcher.AddedLineEndFlag] ? parts[..^1] : parts;
        return parts is [] || (parts is [{ Length: AutoexecPatcher.FingerprintLength } fingerprint] && fingerprint.All(char.IsAsciiHexDigitLower));
    }

    private static bool IsIntact(ReadOnlySpan<byte> text, string fields, List<LineSpan> lines)
    {
        var joined = new List<byte>();
        for (var i = 0; i < lines.Count; i++)
        {
            joined.AddRange(i > 0 ? "\n"u8 : default);
            joined.AddRange(text[lines[i].Start..lines[i].End]);
        }

        var fingerprint = AutoexecPatcher.Fingerprint([.. joined]);
        return fields == $" {fingerprint}" || fields == $" {fingerprint} {AutoexecPatcher.AddedLineEndFlag}";
    }

    private static int AddedLineEnd(ReadOnlySpan<byte> text, string fields, LineSpan opening)
    {
        var before = text[..opening.Start];
        return !fields.Split([' ', '\t']).Contains(AutoexecPatcher.AddedLineEndFlag) || !before.EndsWith("\n"u8) ? 0
            : before.EndsWith("\r\n"u8) && opening.Next - opening.End == 2 ? 2
            : 1;
    }

    private static List<AutoexecSection> Sections(List<AutoexecLine> lines)
    {
        var sections = new List<(AutoexecOwner Owner, List<AutoexecLine> Lines)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (ForeignSection(lines, i) is { } section)
            {
                Add(section.Owner, i + 1, section.Closing);
                i = section.Closing;
            }
            else
            {
                Add(AutoexecOwner.Hand, i, i + 1);
            }
        }

        return [.. sections.Select(section => new AutoexecSection(section.Owner, section.Lines))];

        void Add(AutoexecOwner owner, int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                if (sections.Count == 0 || sections[^1].Owner != owner)
                {
                    sections.Add((owner, []));
                }

                sections[^1].Lines.Add(lines[i]);
            }
        }
    }

    private static (AutoexecOwner Owner, int Closing)? ForeignSection(List<AutoexecLine> lines, int opening)
    {
        if (Opened(lines[opening]) is not { } marker)
        {
            return null;
        }

        for (var i = opening + 1; i < lines.Count && Opened(lines[i]) is null; i++)
        {
            if (lines[i].Text.AsSpan().Trim(Blanks).SequenceEqual(marker.Closing))
            {
                return (marker.Owner, i);
            }
        }

        return null;
    }

    private static (AutoexecOwner Owner, string Closing)? Opened(AutoexecLine line)
    {
        var text = line.Text.AsSpan().Trim(Blanks);
        foreach (var (owner, opening, closing) in _foreignMarkers)
        {
            if (text.SequenceEqual(opening))
            {
                return (owner, closing);
            }
        }

        return null;
    }
}

public enum AutoexecRejection
{
    TooLarge,

    NotText,

    MarkersUnclear,

    Link,
}

public enum AutoexecOwner
{
    Hand,
    Grimoire,
    DeadlockModManager,
}

public sealed record AutoexecLine(string Text, string? Command);

public sealed record AutoexecSection(AutoexecOwner Owner, IReadOnlyList<AutoexecLine> Lines);

public sealed record AutoexecOwnBlock(IReadOnlyList<AutoexecLine> Lines, bool IsIntact);

internal readonly record struct LineSpan(int Start, int End, int Next);

internal sealed record BlockSpan(int Start, int End, int AddedLineEnd, IReadOnlyList<LineSpan> Lines);
