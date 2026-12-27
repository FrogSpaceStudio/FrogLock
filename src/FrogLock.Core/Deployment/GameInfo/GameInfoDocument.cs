using System.Diagnostics.CodeAnalysis;
using System.Text;
using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment.GameInfo;

public sealed class GameInfoDocument
{
    public const int MaxBytes = 1 << 20;

    public const int MaxDepth = 32;

    private GameInfoDocument(ReadOnlyMemory<byte> bytes, IReadOnlyList<SearchPathEntry> entries, IReadOnlyList<BlockMarker> markers)
    {
        Bytes = bytes;
        Entries = entries;
        Markers = markers;
    }

    public ReadOnlyMemory<byte> Bytes { get; }

    public IReadOnlyList<SearchPathEntry> Entries { get; }

    internal IReadOnlyList<BlockMarker> Markers { get; }

    public static bool TryParse(
        ReadOnlyMemory<byte> bytes,
        [NotNullWhen(true)] out GameInfoDocument? document,
        [NotNullWhen(false)] out GameInfoRejection? rejection)
    {
        document = null;
        if (bytes.Length > MaxBytes)
        {
            rejection = GameInfoRejection.At(GameInfoRejectionKind.TooLarge, 0, FailureCode.GameInfoTooLarge, limit: MaxBytes);
            return false;
        }

        var parser = new SearchPathsParser(bytes);
        rejection = parser.Run();
        if (rejection is not null)
        {
            return false;
        }

        document = new GameInfoDocument(bytes, parser.Entries, parser.Markers);
        return true;
    }

    internal static string Text(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);

    internal enum TokenKind
    {
        End,
        Invalid,
        Open,
        Close,
        Comment,
        Quoted,
        Unquoted,
    }

    internal enum Role
    {
        Other,
        GameInfo,
        FileSystem,
        SearchPaths,
        ConVars,
    }

    private enum State
    {
        ExpectKey,
        AfterKey,
        AfterValue,
    }

    internal readonly record struct Token(TokenKind Kind, int Start, int End, int Line)
    {
        public int ContentStart => Kind == TokenKind.Quoted ? Start + 1 : Start;

        public int ContentEnd => Kind == TokenKind.Quoted ? End - 1 : End;
    }

    private readonly record struct Frame(Role Role, int Line);

    internal abstract class Parser(ReadOnlyMemory<byte> bytes)
    {
        private readonly List<Frame> _frames = [];
        private int _position = StartAfterBom(bytes.Span);
        private int _line = 1;
        private GameInfoRejection? _lexicalRejection;

        protected ReadOnlySpan<byte> Source => bytes.Span;

        protected int Depth => _frames.Count;

        protected Role Current => _frames.Count == 0 ? Role.Other : _frames[^1].Role;

        public GameInfoRejection? Run()
        {
            var state = State.ExpectKey;
            Token key = default;
            Token value = default;
            while (true)
            {
                var token = Next();
                if (token.Kind == TokenKind.Invalid)
                {
                    return _lexicalRejection;
                }

                if (token.Kind == TokenKind.Comment)
                {
                    if (Mark(token) is { } markerRejection)
                    {
                        return markerRejection;
                    }

                    continue;
                }

                if (state == State.AfterValue)
                {
                    if (IsCondition(token))
                    {
                        FinishPair(key, value, token);
                        state = State.ExpectKey;
                        continue;
                    }

                    FinishPair(key, value, null);
                    state = State.ExpectKey;
                }

                if (state == State.AfterKey)
                {
                    switch (token.Kind)
                    {
                        case TokenKind.Quoted or TokenKind.Unquoted:
                            value = token;
                            state = State.AfterValue;
                            continue;
                        case TokenKind.Open:
                            if (OpenBlock(key, token) is { } blockRejection)
                            {
                                return blockRejection;
                            }

                            state = State.ExpectKey;
                            continue;
                        default:
                            return GameInfoRejection.At(GameInfoRejectionKind.Malformed, key.Line, FailureCode.GameInfoKeyWithoutValue);
                    }
                }

                switch (token.Kind)
                {
                    case TokenKind.End when _frames.Count > 0:
                        return GameInfoRejection.At(GameInfoRejectionKind.UnbalancedBraces, _frames[^1].Line, FailureCode.GameInfoBraceNotClosed);
                    case TokenKind.End:
                        return Finish();
                    case TokenKind.Close when _frames.Count == 0:
                        return GameInfoRejection.At(GameInfoRejectionKind.UnbalancedBraces, token.Line, FailureCode.GameInfoBraceNotOpened);
                    case TokenKind.Close:
                        var closed = Current;
                        _frames.RemoveAt(_frames.Count - 1);
                        LeaveBlock(closed, token);
                        break;
                    case TokenKind.Open:
                        return GameInfoRejection.At(GameInfoRejectionKind.Malformed, token.Line, FailureCode.GameInfoBlockWithoutKey);
                    case TokenKind.Unquoted when IsCondition(token):
                        return GameInfoRejection.At(GameInfoRejectionKind.Malformed, token.Line, FailureCode.GameInfoConditionWithoutEntry);
                    default:
                        key = token;
                        state = State.AfterKey;
                        break;
                }
            }
        }

        private static int StartAfterBom(ReadOnlySpan<byte> text) => text.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;

        private static bool IsWhitespace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0x0B or 0x0C;

        private bool IsCondition(Token token) => token.Kind == TokenKind.Unquoted && bytes.Span[token.Start] == (byte)'[';

        protected bool Is(Token token, string word) =>
            Ascii.EqualsIgnoreCase(bytes.Span[token.ContentStart..token.ContentEnd], word);

        protected abstract GameInfoRejection? Mark(Token comment);

        protected abstract GameInfoRejection? EnterBlock(Token key);

        protected virtual void LeaveBlock(Role closed, Token close)
        {
        }

        protected abstract void FinishPair(Token key, Token value, Token? condition);

        protected abstract GameInfoRejection? Finish();

        private GameInfoRejection? OpenBlock(Token key, Token open)
        {
            if (EnterBlock(key) is { } rejection)
            {
                return rejection;
            }

            if (_frames.Count >= MaxDepth)
            {
                return GameInfoRejection.At(GameInfoRejectionKind.TooDeep, key.Line, FailureCode.GameInfoTooDeep, limit: MaxDepth);
            }

            var role = (Current, _frames.Count) switch
            {
                (_, 0) when Is(key, "GameInfo") => Role.GameInfo,
                (Role.GameInfo, _) when Is(key, "FileSystem") => Role.FileSystem,
                (Role.FileSystem, _) when Is(key, "SearchPaths") => Role.SearchPaths,
                (Role.GameInfo, _) when Is(key, "ConVars") => Role.ConVars,
                _ => Role.Other,
            };
            _frames.Add(new Frame(role, open.Line));
            return null;
        }

        private Token Next()
        {
            var text = bytes.Span;
            while (_position < text.Length && IsWhitespace(text[_position]))
            {
                _line += text[_position] == (byte)'\n' ? 1 : 0;
                _position++;
            }

            var start = _position;
            if (start >= text.Length)
            {
                return new Token(TokenKind.End, start, start, _line);
            }

            switch (text[start])
            {
                case (byte)'{':
                    _position++;
                    return new Token(TokenKind.Open, start, start + 1, _line);
                case (byte)'}':
                    _position++;
                    return new Token(TokenKind.Close, start, start + 1, _line);
                case (byte)'/' when start + 1 < text.Length && text[start + 1] == (byte)'/':
                    var newline = text[start..].IndexOf((byte)'\n');
                    _position = newline < 0 ? text.Length : start + newline;
                    var end = newline > 0 && text[_position - 1] == (byte)'\r' ? _position - 1 : _position;
                    return new Token(TokenKind.Comment, start, end, _line);
                case (byte)'"':
                    return Quoted(text, start);
                default:
                    while (_position < text.Length && !IsWhitespace(text[_position]) && text[_position] is not ((byte)'"' or (byte)'{' or (byte)'}'))
                    {
                        _position++;
                    }

                    return new Token(TokenKind.Unquoted, start, _position, _line);
            }
        }

        private Token Quoted(ReadOnlySpan<byte> text, int start)
        {
            var length = text[(start + 1)..].IndexOfAny((byte)'"', (byte)'\n');
            if (length < 0 || text[start + 1 + length] == (byte)'\n')
            {
                return Invalid(FailureCode.GameInfoQuoteNotClosed);
            }

            var close = start + 1 + length;
            var backslashes = 0;
            while (close - 1 - backslashes > start && text[close - 1 - backslashes] == (byte)'\\')
            {
                backslashes++;
            }

            if (backslashes % 2 == 1)
            {
                return Invalid(FailureCode.GameInfoEscapedQuote);
            }

            _position = close + 1;
            return new Token(TokenKind.Quoted, start, close + 1, _line);
        }

        private Token Invalid(FailureCode problem)
        {
            _lexicalRejection = GameInfoRejection.At(GameInfoRejectionKind.UnbalancedQuotes, _line, problem);
            return new Token(TokenKind.Invalid, _position, _position, _line);
        }
    }

    private sealed class SearchPathsParser(ReadOnlyMemory<byte> bytes) : Parser(bytes)
    {
        private int _gameInfoKeys;
        private int _fileSystemKeys;
        private int _searchPathsKeys;
        private int _duplicateLine;
        private bool _searchPathsBlock;

        public List<SearchPathEntry> Entries { get; } = [];

        public List<BlockMarker> Markers { get; } = [];

        protected override GameInfoRejection? Finish()
        {
            if (_gameInfoKeys > 1 || _fileSystemKeys > 1 || _searchPathsKeys > 1)
            {
                var which = _gameInfoKeys > 1 ? "GameInfo" : _fileSystemKeys > 1 ? "FileSystem" : "SearchPaths";
                return GameInfoRejection.At(GameInfoRejectionKind.SearchPathsDuplicated, _duplicateLine, FailureCode.GameInfoDuplicated, which);
            }

            return _searchPathsBlock
                ? null
                : GameInfoRejection.At(GameInfoRejectionKind.SearchPathsMissing, 0, FailureCode.GameInfoSearchPathsMissing);
        }

        private void CountKey(Token key)
        {
            if ((Depth == 0 && Is(key, "GameInfo") && ++_gameInfoKeys > 1)
                || (Current == Role.GameInfo && Is(key, "FileSystem") && ++_fileSystemKeys > 1)
                || (Is(key, "SearchPaths") && ++_searchPathsKeys > 1))
            {
                _duplicateLine = _duplicateLine == 0 ? key.Line : _duplicateLine;
            }
        }

        protected override GameInfoRejection? EnterBlock(Token key)
        {
            CountKey(key);
            if (Current == Role.SearchPaths)
            {
                return GameInfoRejection.At(GameInfoRejectionKind.Malformed, key.Line, FailureCode.GameInfoBlockInSearchPaths);
            }

            _searchPathsBlock |= Current == Role.FileSystem && Is(key, "SearchPaths");
            return null;
        }

        protected override void FinishPair(Token key, Token value, Token? condition)
        {
            CountKey(key);
            if (Current != Role.SearchPaths)
            {
                return;
            }

            var span = Source;
            Entries.Add(new SearchPathEntry(
                Text(span[key.ContentStart..key.ContentEnd]),
                Text(span[value.ContentStart..value.ContentEnd]),
                condition is { } c ? Text(span[c.Start..c.End]) : null,
                key.Line)
            {
                Start = key.Start,
                End = (condition ?? value).End,
            });
        }

        protected override GameInfoRejection? Mark(Token comment)
        {
            var text = Source[(comment.Start + 2)..comment.End].Trim(" \t"u8);
            var prefix = GameInfoPatcher.MarkerPrefix;
            if (text.Length < prefix.Length || !Ascii.EqualsIgnoreCase(text[..prefix.Length], prefix))
            {
                return null;
            }

            MarkerKind? kind = Ascii.EqualsIgnoreCase(text, GameInfoPatcher.BeginMarkerText) ? MarkerKind.Begin
                : Ascii.EqualsIgnoreCase(text, GameInfoPatcher.EndMarkerText) ? MarkerKind.End
                : null;
            if (kind is null)
            {
                return GameInfoRejection.At(GameInfoRejectionKind.UnknownMarker, comment.Line, FailureCode.GameInfoUnknownMarker, Text(text));
            }

            Markers.Add(new BlockMarker(kind.Value, comment.Start, comment.End, comment.Line, Current == Role.SearchPaths));
            return null;
        }
    }
}

internal enum MarkerKind
{
    Begin,
    End,
}

internal readonly record struct BlockMarker(MarkerKind Kind, int Start, int End, int Line, bool InSearchPaths);
