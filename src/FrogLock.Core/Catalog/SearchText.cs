using System.Globalization;
using System.Text;

namespace FrogLock.Core.Catalog;

public static class SearchText
{
    public const int Version = 1;

    public const int MaxWords = 8;

    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') >= 0)
        {
            var clean = new StringBuilder(text.Length);
            foreach (var rune in text.EnumerateRunes())
            {
                clean.Append(rune.ToString());
            }

            text = clean.ToString();
        }

        var decomposed = text.Normalize(NormalizationForm.FormKD);
        var folded = new StringBuilder(decomposed.Length);
        Span<char> buffer = stackalloc char[2];
        var pendingSeparator = false;
        var previousUnspaced = false;
        foreach (var rune in decomposed.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (!Rune.IsLetterOrDigit(rune) && category != UnicodeCategory.SpacingCombiningMark)
            {
                pendingSeparator = folded.Length > 0;
                continue;
            }

            var unspaced = IsUnspaced(rune);
            if (folded.Length > 0 && (pendingSeparator || unspaced != previousUnspaced))
            {
                folded.Append(' ');
            }

            pendingSeparator = false;
            previousUnspaced = unspaced;
            var length = Rune.ToLowerInvariant(rune).EncodeToUtf16(buffer);
            folded.Append(buffer[..length]);
        }

        return folded.ToString();
    }

    public static IReadOnlyList<string> Words(string text)
    {
        var words = Tokens(ProviderText.Line(text, CatalogQuery.MaxTextLength));
        return words.Count > MaxWords ? words.GetRange(0, MaxWords) : words;
    }

    internal static List<string> Tokens(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return tokens;
        }

        foreach (var word in Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!IsUnspaced(Rune.GetRuneAt(word, 0)))
            {
                tokens.Add(word);
                continue;
            }

            var runes = word.EnumerateRunes().ToArray();
            if (runes.Length == 1)
            {
                tokens.Add(word);
                continue;
            }

            for (var at = 0; at + 1 < runes.Length; at++)
            {
                tokens.Add(runes[at].ToString() + runes[at + 1].ToString());
            }
        }

        return tokens;
    }

    private static bool IsUnspaced(Rune rune) => rune.Value switch
    {
        >= 0x0E00 and <= 0x0EFF => true,
        >= 0x1000 and <= 0x109F => true,
        >= 0x1780 and <= 0x17FF => true,
        >= 0x3040 and <= 0x30FF => true,
        >= 0x31F0 and <= 0x31FF => true,
        >= 0x3400 and <= 0x4DBF => true,
        >= 0x4E00 and <= 0x9FFF => true,
        >= 0xF900 and <= 0xFAFF => true,
        >= 0x20000 and <= 0x3134F => true,
        _ => false,
    };
}
