using System.Diagnostics;
using System.Text;

namespace FrogLock.Infrastructure.Installations;

internal static class VdfReader
{
    public const int MaxBytes = 1 << 20;

    public const int MaxDepth = 16;

    public static readonly TimeSpan TimeBudget = TimeSpan.FromSeconds(1);

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static VdfObject ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);
        var buffer = new byte[MaxBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
        {
            length += read;
        }

        return Parse(buffer.AsSpan(0, length), TimeBudget);
    }

    public static VdfObject Parse(ReadOnlySpan<byte> utf8, TimeSpan timeBudget)
    {
        if (utf8.Length > MaxBytes)
        {
            throw new VdfException(VdfProblem.TooLarge, 0, $"ocupa más de {MaxBytes / (1 << 20)} MiB");
        }

        ReadOnlySpan<byte> byteOrderMark = [0xEF, 0xBB, 0xBF];
        string text;
        try
        {
            text = _strictUtf8.GetString(utf8.StartsWith(byteOrderMark) ? utf8[byteOrderMark.Length..] : utf8);
        }
        catch (DecoderFallbackException)
        {
            throw new VdfException(VdfProblem.Malformed, 0, "no es texto UTF-8 válido");
        }

        return new Parser(text, timeBudget).Run();
    }

    private enum TokenKind
    {
        Text,
        Open,
        Close,
        End,
    }

    private sealed class Parser(string text, TimeSpan timeBudget)
    {
        private readonly StringBuilder _value = new();
        private readonly long _started = Stopwatch.GetTimestamp();
        private int _position;
        private int _line = 1;

        public VdfObject Run()
        {
            var open = new Stack<(List<VdfEntry> Parent, string Key, int Line)>();
            var current = new List<VdfEntry>();
            string? key = null;
            var keyLine = 0;
            while (true)
            {
                if (Stopwatch.GetElapsedTime(_started) > timeBudget)
                {
                    throw new VdfException(VdfProblem.TimedOut, _line, $"el análisis superó {timeBudget.TotalMilliseconds:0} ms");
                }

                switch (Next(out var value))
                {
                    case TokenKind.Text when key is null:
                        key = value;
                        keyLine = _line;
                        break;
                    case TokenKind.Text:
                        current.Add(new VdfEntry(key, new VdfText(value)));
                        key = null;
                        break;
                    case TokenKind.Open when key is null:
                        throw new VdfException(VdfProblem.Malformed, _line, "un bloque «{» sin clave delante");
                    case TokenKind.Open when open.Count >= MaxDepth:
                        throw new VdfException(VdfProblem.TooDeep, _line, $"anida más de {MaxDepth} niveles");
                    case TokenKind.Open:
                        open.Push((current, key, keyLine));
                        current = [];
                        key = null;
                        break;
                    case TokenKind.Close when key is not null:
                        throw new VdfException(VdfProblem.Malformed, keyLine, $"la clave «{Shorten(key)}» no tiene valor");
                    case TokenKind.Close when open.Count == 0:
                        throw new VdfException(VdfProblem.Malformed, _line, "una llave «}» que no cierra ningún bloque");
                    case TokenKind.Close:
                        var (parent, parentKey, _) = open.Pop();
                        parent.Add(new VdfEntry(parentKey, new VdfObject(current)));
                        current = parent;
                        break;
                    case TokenKind.End when key is not null:
                        throw new VdfException(VdfProblem.Truncated, keyLine, $"termina sin el valor de «{Shorten(key)}»");
                    case TokenKind.End when open.Count > 0:
                        throw new VdfException(VdfProblem.Truncated, open.Peek().Line, $"termina con {open.Count} bloque(s) sin cerrar");
                    case TokenKind.End:
                        return new VdfObject(current);
                }
            }
        }

        private TokenKind Next(out string value)
        {
            value = "";
            SkipBlanksAndComments();
            if (_position == text.Length)
            {
                return TokenKind.End;
            }

            var c = text[_position++];
            switch (c)
            {
                case '{':
                    return TokenKind.Open;
                case '}':
                    return TokenKind.Close;
                case '"':
                    value = QuotedRest();
                    return TokenKind.Text;
                default:
                    throw new VdfException(VdfProblem.Malformed, _line, $"carácter inesperado U+{(int)c:X4}");
            }
        }

        private void SkipBlanksAndComments()
        {
            while (_position < text.Length)
            {
                var c = text[_position];
                if (c == '\n')
                {
                    _line++;
                    _position++;
                }
                else if (c is ' ' or '\t' or '\r')
                {
                    _position++;
                }
                else if (c == '/' && _position + 1 < text.Length && text[_position + 1] == '/')
                {
                    var end = text.IndexOf('\n', _position);
                    _position = end < 0 ? text.Length : end;
                }
                else
                {
                    return;
                }
            }
        }

        private string QuotedRest()
        {
            var startLine = _line;
            _value.Clear();
            while (_position < text.Length)
            {
                var c = text[_position++];
                switch (c)
                {
                    case '"':
                        return _value.ToString();
                    case '\\' when _position < text.Length:
                        var escaped = text[_position++];
                        _value.Append(escaped switch
                        {
                            '\\' => "\\",
                            '"' => "\"",
                            'n' => "\n",
                            't' => "\t",
                            _ => $"\\{escaped}",
                        });
                        _line += escaped == '\n' ? 1 : 0;
                        break;
                    default:
                        _line += c == '\n' ? 1 : 0;
                        _value.Append(c);
                        break;
                }
            }

            throw new VdfException(VdfProblem.Truncated, startLine, "termina dentro de una cadena");
        }

        private static string Shorten(string key) => key.Length <= 40 ? key : key[..40] + "…";
    }
}

internal abstract record VdfNode;

internal sealed record VdfText(string Value) : VdfNode;

internal sealed record VdfObject(IReadOnlyList<VdfEntry> Entries) : VdfNode
{
    public string? Text(string key) => Entries.FirstOrDefault(entry => Is(entry, key) && entry.Node is VdfText)?.Node is VdfText text ? text.Value : null;

    public VdfObject? Object(string key) => Entries.FirstOrDefault(entry => Is(entry, key) && entry.Node is VdfObject)?.Node as VdfObject;

    private static bool Is(VdfEntry entry, string key) => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase);
}

internal sealed record VdfEntry(string Key, VdfNode Node);

internal enum VdfProblem
{
    TooLarge,
    TooDeep,
    Truncated,
    Malformed,
    TimedOut,
}

internal sealed class VdfException(VdfProblem problem, int line, string reason)
    : FormatException(line > 0 ? $"{reason} (línea {line})" : reason)
{
    public VdfProblem Problem { get; } = problem;

    public int Line { get; } = line;
}
