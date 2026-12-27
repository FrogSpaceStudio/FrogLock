using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment.GameInfo;

public sealed class GameInfoPatcher(IReadOnlySet<string> verifiedShapes)
{
    internal const string MarkerPrefix = "froglock-gameinfo/";
    internal const string BeginMarkerText = MarkerPrefix + "1 begin";
    internal const string EndMarkerText = MarkerPrefix + "1 end";

    internal const string UnmountedNote = "froglock off: ";

    private const string FolderPrefix = "froglock_";

    internal static FrozenSet<string> ShippedShapes { get; } =
        FrozenSet.ToFrozenSet(["acc42173a9a124b93120ee2e58aa9c242d897c9a1193e1df06e6bd74f42f60f2"], StringComparer.Ordinal);

    public static GameInfoPatcher Shipped { get; } = new(ShippedShapes);

    public bool TryApply(
        GameInfoDocument document,
        IReadOnlyList<string> folders,
        [NotNullWhen(true)] out GameInfoPatch? patch,
        [NotNullWhen(false)] out GameInfoRejection? rejection)
    {
        foreach (var folder in folders)
        {
            if (!IsManagedFolder(folder))
            {
                throw new ArgumentException($"«{folder}» no es una carpeta froglock_*.", nameof(folders));
            }
        }

        patch = null;
        if (!TryFindBlock(document, out var block, out rejection))
        {
            return false;
        }

        var text = document.Bytes.Span;
        var outside = document.Entries.Where(entry => block is not { } b || entry.End <= b.Start || entry.Start >= b.End).ToList();
        var shape = ShapeFingerprint(outside);
        if (folders.Count == 0)
        {
            var removed = block is { } b ? Join(text[..b.Start], text[b.End..]) : text.ToArray();
            patch = new GameInfoPatch(removed, block is not null, shape, UnverifiedShape: false, EntriesBeforeBlock: []);
            return true;
        }

        var anchor = outside.FirstOrDefault(IsAnchor);
        if (anchor is null)
        {
            rejection = GameInfoRejection.At(GameInfoRejectionKind.AnchorMissing, 0, FailureCode.GameInfoAnchorMissing);
            return false;
        }

        if (block is { } current && anchor.Start < current.End)
        {
            rejection = GameInfoRejection.At(GameInfoRejectionKind.BlockMisplaced, document.Markers[0].Line, FailureCode.GameInfoBlockNotBeforeAnchor);
            return false;
        }

        if (block is null && anchor.Start > 0
            && text[anchor.Start - 1] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x0B or 0x0C or (byte)'"' or (byte)'{' or (byte)'}'))
        {
            rejection = GameInfoRejection.At(GameInfoRejectionKind.BlockMisplaced, anchor.Line, FailureCode.GameInfoAnchorGlued);
            return false;
        }

        var at = block?.Start ?? anchor.Start;
        var after = block?.End ?? anchor.Start;
        var result = block is { } kept
            ? Join(text[..kept.Start], BlockText(text, kept.Start, folders), text[kept.End..])
            : Join(text[..anchor.Start], BlockText(text, anchor.Start, folders), text[anchor.Start..]);
        patch = new GameInfoPatch(
            result,
            !result.AsSpan().SequenceEqual(text),
            shape,
            UnverifiedShape: !verifiedShapes.Contains(shape),
            EntriesBeforeBlock: outside.Where(entry => entry.IsActive && entry.Start < at).ToList())
        {
            EntriesAfterBlock = outside.Where(entry => entry.IsActive && entry.Start >= after && entry.Start < anchor.Start).ToList(),
        };
        return true;
    }

    public bool TryApply(
        GameInfoDocument document,
        IReadOnlyList<string> folders,
        bool alone,
        [NotNullWhen(true)] out GameInfoPatch? patch,
        [NotNullWhen(false)] out GameInfoRejection? rejection)
    {
        var foreign = alone && folders.Count > 0 ? ForeignMounts(document) : [];
        if (foreign.Count == 0)
        {
            return TryApply(document, folders, out patch, out rejection);
        }

        patch = null;
        if (!GameInfoDocument.TryParse(Unmount(document.Bytes.Span, foreign), out var without, out rejection)
            || !TryApply(without, folders, out var applied, out rejection))
        {
            return false;
        }

        patch = applied with { Changed = true, Unmounted = foreign };
        return true;
    }

    public static IReadOnlyList<SearchPathEntry> ForeignMounts(GameInfoDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!TryFindBlock(document, out var block, out _))
        {
            return [];
        }

        var outside = document.Entries.Where(entry => block is not { } b || entry.End <= b.Start || entry.Start >= b.End).ToList();
        return outside.FirstOrDefault(IsAnchor) is not { } anchor ? []
            : [.. outside.Where(entry => entry.IsActive && !IsAnchor(entry) && entry.Key.Equals("Game", StringComparison.OrdinalIgnoreCase)
                && (entry.Start < anchor.Start || FolderIn(entry) is not null))];
    }

    public static IReadOnlyList<string> ForeignFolders(GameInfoDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var found = ForeignMounts(document).Select(entry => (entry.Start, Folder: FolderIn(entry))).ToList();
        var text = document.Bytes.Span;
        var note = Encoding.UTF8.GetBytes($"// {UnmountedNote}");
        for (int at = 0, next; (next = text[at..].IndexOf(note)) >= 0;)
        {
            at += next + note.Length;
            var end = text[at..].IndexOfAny((byte)'\r', (byte)'\n');
            var line = GameInfoDocument.Text(end < 0 ? text[at..] : text.Slice(at, end)).Split('\t', 2);
            if (line.Length == 2)
            {
                found.Add((at, FolderIn(line[1].Split(" //", 2)[0].Trim())));
            }
        }

        return [.. found.OrderBy(folder => folder.Start).Select(folder => folder.Folder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static string? FolderIn(SearchPathEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return FolderIn(entry.Value);
    }

    private static string? FolderIn(string path)
    {
        const string root = "citadel/";
        var value = path.Replace('\\', '/').TrimEnd('/');
        return value.Length > root.Length && value.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? value[root.Length..] : null;
    }

    private static byte[] Unmount(ReadOnlySpan<byte> text, IReadOnlyList<SearchPathEntry> entries)
    {
        var result = new List<byte>(text.Length + (entries.Count * 32));
        var position = 0;
        foreach (var entry in entries.OrderBy(entry => entry.Start))
        {
            result.AddRange(text[position..entry.Start]);
            if (entry.Start > 0 && text[entry.Start - 1] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                result.Add((byte)' ');
            }

            result.AddRange(Encoding.UTF8.GetBytes($"// {UnmountedNote}{entry.Key}\t{entry.Value}"));
            position = entry.End;
            var rest = text[position..];
            var next = rest.IndexOfAnyExcept((byte)' ', (byte)'\t');
            if (next >= 0 && rest[next] is not ((byte)'\r' or (byte)'\n') && !rest[next..].StartsWith("//"u8))
            {
                var (indent, eol) = LineStyle(text, entry.Start);
                result.AddRange(Encoding.ASCII.GetBytes(eol + indent));
                position += next;
            }
        }

        result.AddRange(text[position..]);
        return [.. result];
    }

    internal static bool TryReadBlock(GameInfoDocument document, [NotNullWhen(true)] out IReadOnlyList<string>? folders)
    {
        folders = null;
        if (!TryFindBlock(document, out var block, out _))
        {
            return false;
        }

        const string prefix = "citadel/";
        folders = block is { } b
            ? document.Entries.Where(entry => entry.Start >= b.Start && entry.End <= b.End && entry.Value.StartsWith(prefix, StringComparison.Ordinal))
                .Select(entry => entry.Value[prefix.Length..]).Where(IsManagedFolder).ToList()
            : [];
        return true;
    }

    private static bool IsManagedFolder(string folder) =>
        folder.Length > FolderPrefix.Length
        && folder.StartsWith(FolderPrefix, StringComparison.Ordinal)
        && folder.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    private static bool IsAnchor(SearchPathEntry entry) =>
        entry.IsActive
        && entry.Key.Equals("Game", StringComparison.OrdinalIgnoreCase)
        && entry.Value.Equals("citadel", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindBlock(GameInfoDocument document, out (int Start, int End)? block, [NotNullWhen(false)] out GameInfoRejection? rejection)
    {
        block = null;
        rejection = null;
        var markers = document.Markers;
        if (markers.Count == 0)
        {
            return true;
        }

        if (markers.Count != 2 || markers[0].Kind != MarkerKind.Begin || markers[1].Kind != MarkerKind.End)
        {
            rejection = GameInfoRejection.At(GameInfoRejectionKind.MarkersUnpaired, markers[0].Line,
                markers.Count == 1 ? FailureCode.GameInfoMarkerAlone : FailureCode.GameInfoMarkersUnpaired);
            return false;
        }

        foreach (var marker in markers)
        {
            if (!marker.InSearchPaths || document.Entries.Any(entry => marker.Start > entry.Start && marker.Start < entry.End))
            {
                rejection = GameInfoRejection.At(GameInfoRejectionKind.BlockMisplaced, marker.Line, FailureCode.GameInfoMarkerMisplaced);
                return false;
            }
        }

        block = (markers[0].Start, EndOfBlock(document.Bytes.Span, markers[1].End));
        return true;
    }

    private static int EndOfBlock(ReadOnlySpan<byte> text, int endMarker)
    {
        var position = endMarker;
        position += text[position..].StartsWith("\r\n"u8) ? 2 : text[position..].StartsWith("\n"u8) ? 1 : 0;
        while (position < text.Length && text[position] is (byte)' ' or (byte)'\t')
        {
            position++;
        }

        return position;
    }

    private static byte[] BlockText(ReadOnlySpan<byte> text, int anchor, IReadOnlyList<string> folders)
    {
        var (indent, eol) = LineStyle(text, anchor);
        var block = new StringBuilder().Append("// ").Append(BeginMarkerText).Append(eol);
        foreach (var folder in folders)
        {
            block.Append(indent).Append("Game\tcitadel/").Append(folder).Append(eol);
        }

        block.Append(indent).Append("Mod\tcitadel").Append(eol).Append(indent).Append("Write\tcitadel").Append(eol);
        block.Append(indent).Append("// ").Append(EndMarkerText).Append(eol).Append(indent);
        return Encoding.ASCII.GetBytes(block.ToString());
    }

    internal static (string Indent, string Eol) LineStyle(ReadOnlySpan<byte> text, int at)
    {
        var lineStart = text[..at].LastIndexOf((byte)'\n') + 1;
        var indent = GameInfoDocument.Text(text[lineStart..][..text[lineStart..].IndexOfAnyExcept((byte)' ', (byte)'\t')]);
        var newline = text[at..].IndexOf((byte)'\n');
        var lineEnd = newline >= 0 ? at + newline : text.IndexOf((byte)'\n');
        return (indent, lineEnd > 0 && text[lineEnd - 1] == (byte)'\r' ? "\r\n" : lineEnd >= 0 ? "\n" : "\r\n");
    }

    private static string ShapeFingerprint(IEnumerable<SearchPathEntry> entries)
    {
        using var hash = new CanonicalHash();
        hash.Add("froglock-searchpaths-shape/1");
        foreach (var entry in entries)
        {
            hash.Add(entry.Key).Add(entry.Value).AddOptional(entry.Condition);
        }

        return hash.Finish();
    }

    private static byte[] Join(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c = default, ReadOnlySpan<byte> d = default)
    {
        var result = new byte[a.Length + b.Length + c.Length + d.Length];
        a.CopyTo(result);
        b.CopyTo(result.AsSpan(a.Length));
        c.CopyTo(result.AsSpan(a.Length + b.Length));
        d.CopyTo(result.AsSpan(a.Length + b.Length + c.Length));
        return result;
    }
}

public sealed record GameInfoPatch(
    byte[] Bytes,
    bool Changed,
    string ShapeFingerprint,
    bool UnverifiedShape,
    IReadOnlyList<SearchPathEntry> EntriesBeforeBlock)
{
    public IReadOnlyList<SearchPathEntry> EntriesAfterBlock { get; init; } = [];

    public IReadOnlyList<SearchPathEntry> Unmounted { get; init; } = [];
}
