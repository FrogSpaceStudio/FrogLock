using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Settings;

internal static class OpenSettings
{
    public static void At(INavigator navigator, SettingsSection section) => Open(navigator, section)?.ShowSection(section);

    public static void Version(INavigator navigator) => Open(navigator, SettingsSection.App)?.ShowVersion();

    private static SettingsViewModel? Open(INavigator navigator, SettingsSection section)
    {
        navigator.NavigateTo(new SettingsRoute(), navigator.CurrentRoute is SettingsRoute ? null : section);
        return navigator.Current as SettingsViewModel;
    }
}
