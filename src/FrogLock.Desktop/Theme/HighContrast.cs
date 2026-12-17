using Avalonia.Platform;
using Avalonia.Styling;
using FrogLock.Core.Settings;

namespace FrogLock.Desktop.Theme;

public static class HighContrast
{
    public static ThemeVariant Dark { get; } = new("HighContrastDark", ThemeVariant.Dark);

    public static ThemeVariant Light { get; } = new("HighContrastLight", ThemeVariant.Light);

    public static bool Is(ThemeVariant? variant)
    {
        for (var current = variant; current is not null; current = current.InheritVariant)
        {
            if (current == Dark || current == Light)
            {
                return true;
            }
        }

        return false;
    }

    public static ThemeVariant VariantFor(PlatformColorValues? values, ThemePreference preference = ThemePreference.System,
        ContrastPreference contrast = ContrastPreference.System)
    {
        var light = preference switch
        {
            ThemePreference.Light => true,
            ThemePreference.Dark => false,
            _ => values?.ThemeVariant == PlatformThemeVariant.Light,
        };
        return contrast == ContrastPreference.High || values?.ContrastPreference == ColorContrastPreference.High ? (light ? Light : Dark)
            : preference switch
            {
                ThemePreference.Light => ThemeVariant.Light,
                ThemePreference.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
    }
}
