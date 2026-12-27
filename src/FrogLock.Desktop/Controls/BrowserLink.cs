using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FrogLock.Core.Catalog;

namespace FrogLock.Desktop.Controls;

internal static class BrowserLink
{
    public static Task<bool> OpenAsync(Visual from, ProviderPage page) => OpenAsync(from, page.Address);

    public static async Task<bool> OpenAsync(Visual from, Uri address)
    {
        if (TopLevel.GetTopLevel(from)?.Launcher is not { } launcher)
        {
            return false;
        }

        try
        {
            return await launcher.LaunchUriAsync(address);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
