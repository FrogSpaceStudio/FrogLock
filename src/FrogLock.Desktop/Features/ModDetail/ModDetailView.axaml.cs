using Avalonia.Controls;
using FrogLock.Desktop.Controls;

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
                _detail.OpenPage = page => BrowserLink.OpenAsync(this, page);
            }
        };
    }

    private void OnSeeChangelog(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ChangelogSection.BringIntoView();

    private void OnShowCredits(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ContentCard.BringIntoView();
}
