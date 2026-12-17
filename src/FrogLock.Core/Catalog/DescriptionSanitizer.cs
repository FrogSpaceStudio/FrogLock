using System.Buffers;
using System.Globalization;
using System.Text;

namespace FrogLock.Core.Catalog;

public static class DescriptionSanitizer
{
    public const int MaxInputLength = 256 * 1024;

    public const int MaxOutputLength = 64 * 1024;

    public const int MaxBlocks = 2000;

    public const int MaxTagLength = 4096;

    public const int MaxDepth = 32;

    public const int MaxImages = 24;

    private const int MaxAltLength = 200;

    private const int MaxLinkLength = 2048;

    private const int MaxEntityLength = 32;

    private static readonly HashSet<string> _dropped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "noscript", "noembed", "noframes",
        "template", "textarea", "title", "svg", "math", "video", "audio", "canvas", "select", "head", "xmp", "plaintext",
    };

    private static readonly HashSet<string> _blockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "center", "figure", "figcaption",
        "table", "thead", "tbody", "tfoot", "tr", "ul", "ol", "dl", "dt", "dd", "hr", "details", "summary", "pre", "address",
    };

    private static readonly Dictionary<string, string> _entities = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = " ", ["ensp"] = " ",
        ["emsp"] = " ", ["thinsp"] = " ", ["copy"] = "©", ["reg"] = "®", ["trade"] = "™", ["hellip"] = "…",
        ["mdash"] = "—", ["ndash"] = "–", ["laquo"] = "«", ["raquo"] = "»", ["lsquo"] = "‘", ["rsquo"] = "’",
        ["ldquo"] = "“", ["rdquo"] = "”", ["bull"] = "•", ["middot"] = "·", ["deg"] = "°", ["times"] = "×",
        ["euro"] = "€", ["iexcl"] = "¡", ["iquest"] = "¿", ["aacute"] = "á", ["eacute"] = "é", ["iacute"] = "í",
        ["oacute"] = "ó", ["uacute"] = "ú", ["ntilde"] = "ñ", ["Aacute"] = "Á", ["Eacute"] = "É", ["Iacute"] = "Í",
        ["Oacute"] = "Ó", ["Uacute"] = "Ú", ["Ntilde"] = "Ñ", ["uuml"] = "ü", ["Uuml"] = "Ü",
    };

    private static readonly SearchValues<char> _attributeEnd = SearchValues.Create(" \t\r\n\f/>=");

    public static ModDescription Sanitize(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return ModDescription.Empty;
        }

        var truncated = html.Length > MaxInputLength;
        var output = new Output(truncated);
        new Reader(html.AsSpan(0, Math.Min(html.Length, MaxInputLength)), output).Run();
        return output.Finish();
    }

    public static Uri? SafeLink(string? href)
    {
        var trimmed = href?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLinkLength)
        {
            return null;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            && uri.Host.Length > 0
            && uri.UserInfo.Length == 0
            ? uri
            : null;
    }

    private ref struct Reader(ReadOnlySpan<char> input, Output output)
    {
        private readonly ReadOnlySpan<char> _input = input;
        private int _position;

        private int _nextClose = -1;

        public void Run()
        {
            while (_position < _input.Length && !output.IsFull)
            {
                var next = _input[_position..].IndexOfAny('<', '&');
                if (next < 0)
                {
                    output.Text(_input[_position..]);
                    return;
                }

                output.Text(_input.Slice(_position, next));
                _position += next;
                if (_input[_position] == '&')
                {
                    Entity();
                }
                else if (!Markup())
                {
                    output.Text("<");
                    _position++;
                }
            }
        }

        private void Entity()
        {
            var window = _input[_position..Math.Min(_input.Length, _position + MaxEntityLength)];
            var end = window.IndexOf(';');
            if (end > 1 && Decode(window[1..end]) is { } decoded)
            {
                output.Text(decoded);
                _position += end + 1;
                return;
            }

            output.Text("&");
            _position++;
        }

        private bool Markup()
        {
            var rest = _input[(_position + 1)..];
            if (rest.StartsWith("!--", StringComparison.Ordinal))
            {
                var close = rest[3..].IndexOf("-->", StringComparison.Ordinal);
                _position = close < 0 ? _input.Length : _position + 1 + 3 + close + 3;
                return true;
            }

            if (rest.Length == 0 || !(rest[0] is '!' or '?' or '/' || char.IsAsciiLetter(rest[0])))
            {
                return false;
            }

            if (_nextClose < _position)
            {
                var close = _input[_position..].IndexOf('>');
                _nextClose = close < 0 ? _input.Length : _position + close;
            }

            var length = _nextClose - _position - 1;
            if (_nextClose == _input.Length || length > MaxTagLength)
            {
                return false;
            }

            var tag = rest[..length];
            _position += 1 + length + 1;
            if (tag[0] is '!' or '?')
            {
                return true;
            }

            var closing = tag[0] == '/';
            var body = closing ? tag[1..] : tag;
            var nameLength = 0;
            while (nameLength < body.Length && char.IsAsciiLetterOrDigit(body[nameLength]))
            {
                nameLength++;
            }

            if (nameLength == 0)
            {
                return true;
            }

            var name = body[..nameLength].ToString();
            if (closing)
            {
                output.Close(name);
            }
            else if (_dropped.Contains(name))
            {
                SkipUntilClosed(name);
            }
            else
            {
                output.Open(name, body[nameLength..]);
            }

            return true;
        }

        private void SkipUntilClosed(string name)
        {
            while (_position < _input.Length)
            {
                var close = _input[_position..].IndexOf("</", StringComparison.Ordinal);
                if (close < 0)
                {
                    break;
                }

                _position += close + 2;
                var rest = _input[_position..];
                if (rest.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                    && (rest.Length == name.Length || !char.IsAsciiLetterOrDigit(rest[name.Length])))
                {
                    var end = rest.IndexOf('>');
                    _position = end < 0 ? _input.Length : _position + end + 1;
                    return;
                }
            }

            _position = _input.Length;
        }
    }

    private static string? Attribute(ReadOnlySpan<char> attributes, string wanted)
    {
        var i = 0;
        while (i < attributes.Length)
        {
            while (i < attributes.Length && (char.IsWhiteSpace(attributes[i]) || attributes[i] == '/'))
            {
                i++;
            }

            var nameEnd = attributes[i..].IndexOfAny(_attributeEnd);
            var name = nameEnd < 0 ? attributes[i..] : attributes.Slice(i, nameEnd);
            i += name.Length;
            while (i < attributes.Length && char.IsWhiteSpace(attributes[i]))
            {
                i++;
            }

            if (name.IsEmpty)
            {
                i++;
                continue;
            }

            if (i >= attributes.Length || attributes[i] != '=')
            {
                continue;
            }

            i++;
            while (i < attributes.Length && char.IsWhiteSpace(attributes[i]))
            {
                i++;
            }

            ReadOnlySpan<char> value;
            if (i < attributes.Length && attributes[i] is '"' or '\'')
            {
                var quote = attributes[i];
                var close = attributes[(i + 1)..].IndexOf(quote);
                value = close < 0 ? attributes[(i + 1)..] : attributes.Slice(i + 1, close);
                i += value.Length + 2;
            }
            else
            {
                var end = i;
                while (end < attributes.Length && !char.IsWhiteSpace(attributes[end]))
                {
                    end++;
                }

                value = attributes[i..end];
                i = end;
            }

            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return DecodeAll(value);
            }
        }

        return null;
    }

    private static string DecodeAll(ReadOnlySpan<char> value)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '&')
            {
                var window = value[i..Math.Min(value.Length, i + MaxEntityLength)];
                var end = window.IndexOf(';');
                if (end > 1 && Decode(window[1..end]) is { } decoded)
                {
                    text.Append(decoded);
                    i += end;
                    continue;
                }
            }

            text.Append(value[i]);
        }

        return text.ToString();
    }

    private static string? Decode(ReadOnlySpan<char> entity)
    {
        if (entity[0] != '#')
        {
            return _entities.GetValueOrDefault(entity.ToString());
        }

        var hex = entity.Length > 1 && entity[1] is 'x' or 'X';
        var digits = entity[(hex ? 2 : 1)..];
        if (digits.IsEmpty || digits.Length > 8
            || !int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return Rune.IsValid(value) && value != 0 ? new Rune(value).ToString() : "�";
    }

    private static Uri? ImageLink(string? source)
    {
        var trimmed = source?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = "https:" + trimmed;
        }
        else if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed[7..];
        }

        return SafeLink(trimmed);
    }

    private static DescriptionColor ColorOf(ReadOnlySpan<char> attributes)
    {
        if (Attribute(attributes, "class") is { } classes)
        {
            foreach (var name in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (name.Length > 5 && name.EndsWith("Color", StringComparison.Ordinal) && Named(name[..^5]) is not DescriptionColor.None and var named)
                {
                    return named;
                }
            }
        }

        if (Attribute(attributes, "color") is { } value && ParseColor(value) is not DescriptionColor.None and var parsed)
        {
            return parsed;
        }

        foreach (var declaration in (Attribute(attributes, "style") ?? "").Split(';'))
        {
            var colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && declaration[..colon].Trim().Equals("color", StringComparison.OrdinalIgnoreCase))
            {
                return ParseColor(declaration[(colon + 1)..]);
            }
        }

        return DescriptionColor.None;
    }

    internal static DescriptionColor ParseColor(string value)
    {
        var text = value.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
        if (text.StartsWith('#'))
        {
            var hex = text[1..];
            if (hex.Length is 3 or 4)
            {
                hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            }

            return hex.Length is 6 or 8 && int.TryParse(hex.AsSpan(0, 6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)
                ? Classify((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF)
                : DescriptionColor.None;
        }

        if (text.StartsWith("rgb", StringComparison.Ordinal) && text.IndexOf('(', StringComparison.Ordinal) is > 0 and var open)
        {
            var parts = text[(open + 1)..].TrimEnd(')').Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 3 && Channel(parts[0]) is { } r && Channel(parts[1]) is { } g && Channel(parts[2]) is { } b
                ? Classify(r, g, b)
                : DescriptionColor.None;
        }

        return Named(text);
    }

    private static int? Channel(string part)
    {
        var percent = part.EndsWith('%');
        return double.TryParse(percent ? part[..^1] : part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? (int)Math.Clamp(percent ? number * 2.55 : number, 0, 255)
            : null;
    }

    private static DescriptionColor Classify(int red, int green, int blue)
    {
        var max = Math.Max(red, Math.Max(green, blue)) / 255.0;
        var min = Math.Min(red, Math.Min(green, blue)) / 255.0;
        var lightness = (max + min) / 2;
        var delta = max - min;
        var saturation = delta == 0 ? 0 : delta / (1 - Math.Abs((2 * lightness) - 1));
        if (saturation < 0.25 || lightness < 0.12 || lightness > 0.94)
        {
            return DescriptionColor.None;
        }

        var (r, g, b) = (red / 255.0, green / 255.0, blue / 255.0);
        var hue = max == r ? 60 * (((g - b) / delta) % 6)
            : max == g ? 60 * (((b - r) / delta) + 2)
            : 60 * (((r - g) / delta) + 4);
        hue = hue < 0 ? hue + 360 : hue;
        return hue switch
        {
            < 15 => DescriptionColor.Red,
            < 40 => DescriptionColor.Orange,
            < 70 => DescriptionColor.Yellow,
            < 165 => DescriptionColor.Green,
            < 255 => DescriptionColor.Blue,
            < 290 => DescriptionColor.Purple,
            < 340 => DescriptionColor.Pink,
            _ => DescriptionColor.Red,
        };
    }

    private static DescriptionColor Named(string name) => name.ToLowerInvariant() switch
    {
        "red" or "darkred" or "crimson" or "firebrick" or "tomato" or "indianred" => DescriptionColor.Red,
        "orange" or "darkorange" or "coral" or "orangered" or "chocolate" => DescriptionColor.Orange,
        "yellow" or "gold" or "goldenrod" or "khaki" => DescriptionColor.Yellow,
        "green" or "lime" or "limegreen" or "darkgreen" or "forestgreen" or "seagreen" or "springgreen" or "olive" => DescriptionColor.Green,
        "blue" or "navy" or "royalblue" or "dodgerblue" or "deepskyblue" or "skyblue" or "steelblue" or "cyan" or "aqua" or "teal" => DescriptionColor.Blue,
        "purple" or "violet" or "indigo" or "blueviolet" or "darkviolet" or "mediumpurple" => DescriptionColor.Purple,
        "pink" or "hotpink" or "deeppink" or "magenta" or "fuchsia" => DescriptionColor.Pink,
        _ => DescriptionColor.None,
    };

    private sealed class Output(bool truncated)
    {
        private readonly List<DescriptionBlock> _blocks = [];
        private readonly List<DescriptionRun> _runs = [];
        private readonly StringBuilder _text = new();
        private DescriptionBlockKind _kind = DescriptionBlockKind.Paragraph;
        private readonly DescriptionColor[] _spans = new DescriptionColor[MaxDepth];
        private int _strong;
        private int _emphasis;
        private int _underline;
        private int _strike;
        private int _code;
        private int _preformatted;
        private int _spanCount;

        private int _ignoredSpans;
        private DescriptionColor _color;
        private int _images;
        private int _links;
        private Uri? _link;
        private RunStyle _runStyle;
        private Uri? _runLink;
        private DescriptionColor _runColor;
        private bool _pendingSpace;

        private RunStyle _spaceStyle;
        private Uri? _spaceLink;
        private DescriptionColor _spaceColor;
        private bool _blockHasText;
        private int _emitted;
        private bool _truncated = truncated;

        public bool IsFull => _emitted >= MaxOutputLength || _blocks.Count >= MaxBlocks;

        public void Text(ReadOnlySpan<char> text)
        {
            var i = 0;
            while (i < text.Length && !IsFull)
            {
                if (Rune.DecodeFromUtf16(text[i..], out var rune, out var consumed) != OperationStatus.Done)
                {
                    rune = Rune.ReplacementChar;
                }

                i += Math.Max(consumed, 1);
                if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
                {
                    if (_preformatted > 0 && rune.Value == '\n')
                    {
                        LineBreak();
                    }
                    else if (Rune.IsWhiteSpace(rune))
                    {
                        MarkSpace();
                    }

                    continue;
                }

                if (ProviderText.IsHidden(rune))
                {
                    continue;
                }

                Append(rune.ToString(), allowSpace: true);
            }
        }

        public void Open(string name, ReadOnlySpan<char> attributes)
        {
            switch (name.ToUpperInvariant())
            {
                case "B" or "STRONG":
                    _strong = Math.Min(_strong + 1, MaxDepth);
                    break;
                case "I" or "EM":
                    _emphasis = Math.Min(_emphasis + 1, MaxDepth);
                    break;
                case "U" or "INS":
                    _underline = Math.Min(_underline + 1, MaxDepth);
                    break;
                case "S" or "DEL" or "STRIKE":
                    _strike = Math.Min(_strike + 1, MaxDepth);
                    break;
                case "CODE" or "KBD" or "SAMP" or "TT":
                    _code = Math.Min(_code + 1, MaxDepth);
                    break;
                case "SPAN" or "FONT":
                    OpenSpan(ColorOf(attributes));
                    break;
                case "IMG":
                    Image(ImageLink(Attribute(attributes, "src")), Attribute(attributes, "alt"));
                    break;
                case "HR":
                    Rule();
                    break;
                case "A":
                    _links = Math.Min(_links + 1, MaxDepth);
                    _link = _links == 1 ? SafeLink(Attribute(attributes, "href")) : _link;
                    break;
                case "BR":
                    LineBreak();
                    break;
                case "TD" or "TH":
                    MarkSpace();
                    break;
                case "H1" or "H2" or "H3" or "H4" or "H5" or "H6":
                    StartBlock(DescriptionBlockKind.Heading);
                    break;
                case "LI":
                    StartBlock(DescriptionBlockKind.ListItem);
                    break;
                case "BLOCKQUOTE":
                    StartBlock(DescriptionBlockKind.Quote);
                    break;
                case "PRE":
                    StartBlock(DescriptionBlockKind.Paragraph);
                    _preformatted = Math.Min(_preformatted + 1, MaxDepth);
                    _code = Math.Min(_code + 1, MaxDepth);
                    break;
                default:
                    if (_blockElements.Contains(name))
                    {
                        StartBlock(DescriptionBlockKind.Paragraph);
                    }

                    break;
            }
        }

        public void Close(string name)
        {
            switch (name.ToUpperInvariant())
            {
                case "B" or "STRONG":
                    _strong = Math.Max(_strong - 1, 0);
                    break;
                case "I" or "EM":
                    _emphasis = Math.Max(_emphasis - 1, 0);
                    break;
                case "U" or "INS":
                    _underline = Math.Max(_underline - 1, 0);
                    break;
                case "S" or "DEL" or "STRIKE":
                    _strike = Math.Max(_strike - 1, 0);
                    break;
                case "CODE" or "KBD" or "SAMP" or "TT":
                    _code = Math.Max(_code - 1, 0);
                    break;
                case "SPAN" or "FONT":
                    CloseSpan();
                    break;
                case "A":
                    _links = Math.Max(_links - 1, 0);
                    _link = _links == 0 ? null : _link;
                    break;
                case "H1" or "H2" or "H3" or "H4" or "H5" or "H6" or "LI" or "BLOCKQUOTE":
                    StartBlock(DescriptionBlockKind.Paragraph);
                    break;
                case "PRE":
                    StartBlock(DescriptionBlockKind.Paragraph);
                    _preformatted = Math.Max(_preformatted - 1, 0);
                    _code = Math.Max(_code - 1, 0);
                    break;
                default:
                    if (_blockElements.Contains(name))
                    {
                        StartBlock(DescriptionBlockKind.Paragraph);
                    }

                    break;
            }
        }

        public ModDescription Finish()
        {
            EndBlock();
            if (_blocks.Count > 0 && _blocks[^1].Kind == DescriptionBlockKind.Rule)
            {
                _blocks.RemoveAt(_blocks.Count - 1);
            }

            return _blocks.Count == 0 && !_truncated ? ModDescription.Empty : new ModDescription(_blocks, _truncated);
        }

        private void LineBreak()
        {
            if (_blockHasText && !_text.ToString().EndsWith("\n\n", StringComparison.Ordinal))
            {
                Append("\n", allowSpace: false);
            }

            _pendingSpace = false;
        }

        private void Append(string text, bool allowSpace)
        {
            if (_emitted + text.Length + 1 > MaxOutputLength || _blocks.Count >= MaxBlocks)
            {
                _truncated = true;
                _emitted = MaxOutputLength;
                return;
            }

            if (_pendingSpace && allowSpace && !EndsWithBreak())
            {
                Write(" ", _spaceStyle, _spaceLink, _spaceColor);
            }

            _pendingSpace = false;
            Write(text, CurrentStyle, _link, _color);
            _blockHasText = true;
        }

        private RunStyle CurrentStyle => (_strong > 0 ? RunStyle.Strong : RunStyle.None) | (_emphasis > 0 ? RunStyle.Emphasis : RunStyle.None)
            | (_underline > 0 ? RunStyle.Underline : RunStyle.None) | (_strike > 0 ? RunStyle.Strike : RunStyle.None)
            | (_code > 0 ? RunStyle.Code : RunStyle.None);

        private void OpenSpan(DescriptionColor color)
        {
            if (_spanCount == MaxDepth)
            {
                _ignoredSpans++;
                return;
            }

            _spans[_spanCount++] = color;
            _color = color == DescriptionColor.None ? _color : color;
        }

        private void CloseSpan()
        {
            if (_ignoredSpans > 0)
            {
                _ignoredSpans--;
                return;
            }

            if (_spanCount == 0)
            {
                return;
            }

            _spanCount--;
            _color = DescriptionColor.None;
            for (var i = _spanCount - 1; i >= 0 && _color == DescriptionColor.None; i--)
            {
                _color = _spans[i];
            }
        }

        private void Image(Uri? source, string? alt)
        {
            if (source is null || _images >= MaxImages || IsFull)
            {
                return;
            }

            var kind = _kind;
            EndBlock();
            var text = ProviderText.Line(alt, MaxAltLength);
            _blocks.Add(new DescriptionBlock(DescriptionBlockKind.Image, text.Length > 0 ? [new DescriptionRun(text)] : [], source, _link));
            _emitted += text.Length;
            _images++;
            _kind = kind;
        }

        private void Rule()
        {
            EndBlock();
            if (_blocks.Count > 0 && _blocks[^1].Kind != DescriptionBlockKind.Rule && !IsFull)
            {
                _blocks.Add(new DescriptionBlock(DescriptionBlockKind.Rule, []));
            }

            _kind = DescriptionBlockKind.Paragraph;
        }

        private void MarkSpace()
        {
            if (_blockHasText && !_pendingSpace)
            {
                _pendingSpace = true;
                _spaceStyle = CurrentStyle;
                _spaceLink = _link;
                _spaceColor = _color;
            }
        }

        private void Write(string text, RunStyle style, Uri? link, DescriptionColor color)
        {
            if (style != _runStyle || link != _runLink || color != _runColor)
            {
                EndRun();
                _runStyle = style;
                _runLink = link;
                _runColor = color;
            }

            _text.Append(text);
            _emitted += text.Length;
        }

        private bool EndsWithBreak() =>
            (_text.Length > 0 && _text[^1] == '\n') || (_text.Length == 0 && _runs.Count > 0 && _runs[^1].Text.EndsWith('\n'));

        private void EndRun()
        {
            if (_text.Length == 0)
            {
                return;
            }

            var text = _text.ToString();
            _text.Clear();
            if (_runs.Count > 0 && _runs[^1].Style == _runStyle && _runs[^1].Link == _runLink && _runs[^1].Color == _runColor)
            {
                _runs[^1] = _runs[^1] with { Text = _runs[^1].Text + text };
            }
            else
            {
                _runs.Add(new DescriptionRun(text, _runStyle, _runLink, _runColor));
            }
        }

        private void StartBlock(DescriptionBlockKind kind)
        {
            EndBlock();
            _kind = kind;
        }

        private void EndBlock()
        {
            EndRun();
            _pendingSpace = false;
            _blockHasText = false;
            if (_runs.Count == 0)
            {
                return;
            }

            var last = _runs[^1];
            var trimmed = last.Text.TrimEnd('\n', ' ');
            if (trimmed.Length == 0)
            {
                _runs.RemoveAt(_runs.Count - 1);
            }
            else
            {
                _runs[^1] = last with { Text = trimmed };
            }

            if (_runs.Count > 0 && _blocks.Count < MaxBlocks)
            {
                _blocks.Add(new DescriptionBlock(_kind, [.. _runs]));
            }
            else if (_runs.Count > 0)
            {
                _truncated = true;
            }

            _runs.Clear();
        }
    }
}
