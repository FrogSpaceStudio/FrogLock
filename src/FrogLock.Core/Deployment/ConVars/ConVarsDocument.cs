using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using FrogLock.Core.Deployment.GameInfo;
using Role = FrogLock.Core.Deployment.GameInfo.GameInfoDocument.Role;
using Token = FrogLock.Core.Deployment.GameInfo.GameInfoDocument.Token;

namespace FrogLock.Core.Deployment.ConVars;

public sealed partial class ConVarsDocument
{
    private static readonly (ConVarsOwner Owner, string Opening, string Closing, string Line)[] _foreignMarks =
    [
        (ConVarsOwner.DeadlockModManager,
            "// ==== Deadlock Mod Manager \u00B7 Performance BEGIN", "// ==== Deadlock Mod Manager \u00B7 Performance END", "// dmm-perf"),
        (ConVarsOwner.Grimoire,
            "// ==== Grimoire Performance Config BEGIN", "// ==== Grimoire Performance Config END", "// grimoire-perf"),
    ];

    private ConVarsDocument(
        ReadOnlyMemory<byte> bytes, int close, IReadOnlyList<ConVarEntry> outside, IReadOnlyList<EntrySpan> outsideSpans,
        ConVarsOwnBlock? block, OwnBlockSpan? span, IReadOnlySet<ConVarsOwner> otherManagers)
    {
        Bytes = bytes;
        Close = close;
        Outside = outside;
        OutsideSpans = outsideSpans;
        Block = block;
        Span = span;
        OtherManagers = otherManagers;
    }

    public ReadOnlyMemory<byte> Bytes { get; }

    public IReadOnlyList<ConVarEntry> Outside { get; }

    public ConVarsOwnBlock? Block { get; }

    public IReadOnlySet<ConVarsOwner> OtherManagers { get; }

    internal int Close { get; }

    internal IReadOnlyList<EntrySpan> OutsideSpans { get; }

    internal OwnBlockSpan? Span { get; }

    public static bool TryParse(
        ReadOnlyMemory<byte> bytes,
        [NotNullWhen(true)] out ConVarsDocument? document,
        [NotNullWhen(false)] out ConVarsRejection? rejection)
    {
        if (bytes.Length > GameInfoDocument.MaxBytes)
        {
            document = null;
            rejection = ConVarsRejection.Unreadable;
            return false;
        }

        return TryRead(bytes, out document, out rejection);
    }

    internal static bool TryRead(
        ReadOnlyMemory<byte> bytes,
        [NotNullWhen(true)] out ConVarsDocument? document,
        [NotNullWhen(false)] out ConVarsRejection? rejection)
    {
        document = null;
        var reader = new Reader(bytes);
        (int Start, int End)? own = null;
        rejection = reader.Run() is not null ? ConVarsRejection.Unreadable
            : reader.IsDuplicated ? ConVarsRejection.SectionDuplicated
            : reader.Close is null ? ConVarsRejection.SectionMissing
            : !reader.TryFindBlock(out own) ? ConVarsRejection.MarkersUnclear
            : null;
        if (rejection is not null)
        {
            return false;
        }

        var close = reader.Close!.Value;
        var (block, span) = own is { } found ? reader.OwnBlock(found.Start, found.End) : (null, null);
        var outside = reader.Entries.Where(entry => IsOutside(entry.Span.Start)).ToList();

        var marks = reader.ForeignMarks.Where(mark => mark.Start < close && IsOutside(mark.Start)).ToList();
        document = new ConVarsDocument(
            bytes, close, Owned(outside, marks), [.. outside.Select(entry => entry.Span)],
            block, span, reader.ForeignMarks.Select(mark => mark.Owner).ToHashSet());
        return true;

        bool IsOutside(int at) => own is not { } b || at < b.Start || at >= b.End;
    }

    private static List<ConVarEntry> Owned(List<ParsedEntry> entries, List<ForeignMark> marks)
    {
        var managers = marks.GroupBy(mark => mark.Owner, (_, own) => Sections(own)).ToList();
        var lines = marks.Where(mark => mark.Kind == ForeignMarkKind.Line).ToList();
        var owned = new List<ConVarEntry>(entries.Count);
        var line = 0;
        foreach (var entry in entries)
        {
            MarkedSection? inside = null;
            foreach (var sections in managers)
            {
                while (sections.TryPeek(out var passed) && passed.End < entry.Span.Start)
                {
                    sections.Dequeue();
                }

                if (sections.TryPeek(out var section) && section.Start < entry.Span.End && (inside is null || section.Start > inside.Value.Start))
                {
                    inside = section;
                }
            }

            while (line < lines.Count && lines[line].Line < entry.Span.Key.Line)
            {
                line++;
            }

            var owner = inside?.Owner ?? (line < lines.Count && lines[line].Line <= entry.Span.Last.Line ? lines[line].Owner : ConVarsOwner.File);
            owned.Add(new ConVarEntry(entry.Name, entry.Value, owner, entry.Condition));
        }

        return owned;
    }

    private static Queue<MarkedSection> Sections(IEnumerable<ForeignMark> own)
    {
        var sections = new Queue<MarkedSection>();
        ForeignMark? open = null;
        foreach (var mark in own.Where(mark => mark.Kind != ForeignMarkKind.Line))
        {
            if (mark.Kind == ForeignMarkKind.Closing && open is { } opening)
            {
                sections.Enqueue(new MarkedSection(mark.Owner, opening.Start, mark.Start));
            }

            open = mark.Kind == ForeignMarkKind.Opening ? mark : null;
        }

        return sections;
    }

    [GeneratedRegex("^" + ConVarsPatcher.BeginMarkerText + @"(?: [0-9a-f]{16})?(?<eol> \+eol)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex OpeningPattern();

    private enum ForeignMarkKind
    {
        Opening,
        Closing,
        Line,
    }

    private readonly record struct ForeignMark(ConVarsOwner Owner, ForeignMarkKind Kind, int Start, int Line);

    private readonly record struct MarkedSection(ConVarsOwner Owner, int Start, int End);

    private readonly record struct OwnMarker(bool Opens, int LineStart, Token Comment, bool AddedLineEnd, bool AfterComment);

    private readonly record struct ParsedEntry(string Name, string? Value, string? Condition, EntrySpan Span);

    private sealed class Reader(ReadOnlyMemory<byte> bytes) : GameInfoDocument.Parser(bytes)
    {
        private readonly List<OwnMarker> _markers = [];
        private bool _unclearMarker;
        private int _gameInfoKeys;
        private int _sectionKeys;
        private int _lastCommentLine;
        private Token _nested;

        public List<ParsedEntry> Entries { get; } = [];

        public List<ForeignMark> ForeignMarks { get; } = [];

        public int? Close { get; private set; }

        public bool IsDuplicated => _gameInfoKeys > 1 || _sectionKeys > 1;

        public bool TryFindBlock(out (int Start, int End)? block)
        {
            block = null;
            if (_unclearMarker || _markers is not ([] or [{ Opens: true }, { Opens: false }])
                || _markers.Exists(marker => Entries.Exists(entry => marker.Comment.Start > entry.Span.Start && marker.Comment.Start < entry.Span.End)))
            {
                return false;
            }

            if (_markers is [var opening, var closing])
            {
                block = (opening.LineStart, closing.Comment.End + LineEnd(closing.Comment).Length);
            }

            return true;
        }

        public (ConVarsOwnBlock Block, OwnBlockSpan Span) OwnBlock(int start, int end)
        {
            var opening = _markers[0];
            var inside = Entries.Where(entry => entry.Span.Start >= start && entry.Span.End <= end).ToList();
            var settings = inside.Where(entry => entry.Value is not null).Select(entry => new ConVarSetting(entry.Name, entry.Value!)).ToList();
            var hasOther = inside.Exists(entry => entry.Value is null || entry.Condition is not null);
            var indent = GameInfoDocument.Text(Source[start..opening.Comment.Start]);
            var eol = LineEnd(opening.Comment);
            var isIntact = Source[start..end].SequenceEqual(ConVarsPatcher.BlockText(settings, indent, eol, opening.AddedLineEnd));
            return (new ConVarsOwnBlock(settings, isIntact, hasOther), new OwnBlockSpan(start, end, indent, eol, AddedLineEnd(opening, end, eol)));
        }

        protected override GameInfoRejection? Mark(Token comment)
        {
            var text = GameInfoDocument.Text(Source[comment.Start..comment.End]);
            var lineStart = Source[..comment.Start].LastIndexOf((byte)'\n') + 1;
            var ownsLine = !Source[lineStart..comment.Start].ContainsAnyExcept((byte)' ', (byte)'\t');
            var note = text[2..].Trim(' ', '\t');
            if (note.StartsWith(ConVarsPatcher.MarkerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var opening = OpeningPattern().Match(note);
                _unclearMarker |= !ownsLine || Current != Role.ConVars || !(opening.Success || note == ConVarsPatcher.EndMarkerText);
                _markers.Add(new OwnMarker(opening.Success, lineStart, comment, opening.Groups["eol"].Success, _lastCommentLine == comment.Line - 1));
            }
            else if (!note.StartsWith(GameInfoPatcher.UnmountedNote, StringComparison.Ordinal))
            {
                AddForeignMarks(text, ownsLine, comment);
            }

            _lastCommentLine = comment.Line;
            return null;
        }

        protected override GameInfoRejection? EnterBlock(Token key)
        {
            CountKey(key);
            _nested = Current == Role.ConVars ? key : _nested;
            return null;
        }

        protected override void LeaveBlock(Role closed, Token close)
        {
            if (closed == Role.ConVars)
            {
                Close = close.Start;
            }
            else if (Current == Role.ConVars)
            {
                Add(_nested, null, null, close);
            }
        }

        protected override void FinishPair(Token key, Token value, Token? condition)
        {
            CountKey(key);
            if (Current == Role.ConVars)
            {
                Add(key, value, condition, condition ?? value);
            }
        }

        protected override GameInfoRejection? Finish() => null;

        private void CountKey(Token key)
        {
            _gameInfoKeys += Depth == 0 && Is(key, "GameInfo") ? 1 : 0;
            _sectionKeys += Current == Role.GameInfo && Is(key, "ConVars") ? 1 : 0;
        }

        private void Add(Token key, Token? value, Token? condition, Token last)
        {
            Entries.Add(new ParsedEntry(Content(key), value is { } v ? Content(v) : null, condition is { } c ? Content(c) : null, new EntrySpan(key, last)));
        }

        private string Content(Token token) => GameInfoDocument.Text(Source[token.ContentStart..token.ContentEnd]);

        private void AddForeignMarks(string text, bool ownsLine, Token comment)
        {
            foreach (var (owner, opening, closing, line) in _foreignMarks)
            {
                ForeignMarkKind? kind = ownsLine && text.StartsWith(opening, StringComparison.Ordinal) ? ForeignMarkKind.Opening
                    : ownsLine && text.StartsWith(closing, StringComparison.Ordinal) ? ForeignMarkKind.Closing
                    : text.Contains(line, StringComparison.Ordinal) ? ForeignMarkKind.Line
                    : null;
                if (kind is { } found)
                {
                    ForeignMarks.Add(new ForeignMark(owner, found, comment.Start, comment.Line));
                }
            }
        }

        private string LineEnd(Token comment) => Source[comment.End] == (byte)'\r' ? "\r\n" : "\n";

        private int AddedLineEnd(OwnMarker opening, int end, string eol) =>
            !opening.AddedLineEnd || opening.AfterComment || !Source[end..Close!.Value].Trim(ConVarsPatcher.Whitespace).IsEmpty ? 0
            : eol.Length == 2 && Source[..opening.LineStart].EndsWith("\r\n"u8) ? 2
            : 1;
    }
}

public enum ConVarsRejection
{
    Unreadable,

    SectionMissing,

    SectionDuplicated,

    MarkersUnclear,

    Missing,

    Link,
}

public enum ConVarsOwner
{
    File,
    DeadlockModManager,
    Grimoire,
}

public sealed record ConVarEntry(string Name, string? Value, ConVarsOwner Owner, string? Condition = null);

public sealed record ConVarSetting(string Name, string Value);

public sealed record ConVarsOwnBlock(IReadOnlyList<ConVarSetting> Settings, bool IsIntact, bool HasOtherEntries);

internal readonly record struct EntrySpan(Token Key, Token Last)
{
    public int Start => Key.Start;

    public int End => Last.End;
}

internal sealed record OwnBlockSpan(int Start, int End, string Indent, string Eol, int AddedLineEnd);
