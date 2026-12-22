using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FrogLock.Core.Catalog;

namespace FrogLock.Desktop.Controls;

internal static class BrowserLink
{
    public static async Task<bool> OpenAsync(Visual from, ProviderPage page)
    {
        if (TopLevel.GetTopLevel(from)?.Launcher is not { } launcher)
        {
            return false;
        }

        try
        {
            return await launcher.LaunchUriAsync(page.Address);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
