using System.Globalization;
using System.Text.RegularExpressions;

namespace FrogLock.Core.Personalization;

internal static partial class DecimalText
{
    public static bool TryRead(string text, out decimal value)
    {
        value = 0;
        if (!NumberPattern().IsMatch(text))
        {
            return false;
        }

        if (!decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            value = decimal.MaxValue;
        }

        return true;
    }

    public static string Write(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^[0-9]*[.,]?[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}
