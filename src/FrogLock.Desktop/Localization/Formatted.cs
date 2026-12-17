using Avalonia.Data.Converters;

namespace FrogLock.Desktop.Localization;

public static class Formatted
{
    public static IValueConverter Text { get; } =
        new FuncValueConverter<object?, string, string>((value, format) => Localized.Format(format ?? "{0}", value));
}
