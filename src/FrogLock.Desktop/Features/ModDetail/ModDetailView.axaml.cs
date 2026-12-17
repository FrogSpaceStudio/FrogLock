using System.ComponentModel;
using Avalonia.Controls;
using FrogLock.Core.Catalog;

namespace FrogLock.Desktop.Features.ModDetail;

public sealed partial class ModDetailView : UserControl
{
    private ModDetailViewModel? _detail;

    public ModDetailView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_detail is not null)
            {
                _detail.OpenPage = null;
            }

            _detail = DataContext as ModDetailViewModel;
            if (_detail is not null)
            {
                _detail.OpenPage = OpenPageAsync;
            }
        };
    }

    private void OnSeeChangelog(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ChangelogSection.BringIntoView();

    private void OnShowCredits(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ContentCard.BringIntoView();

    private async Task<bool> OpenPageAsync(ProviderPage page)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is not { } launcher)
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
