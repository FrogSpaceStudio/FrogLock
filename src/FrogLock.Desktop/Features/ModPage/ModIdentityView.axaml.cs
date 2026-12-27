using Avalonia.Controls;
using Avalonia.Interactivity;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class ModIdentityView : UserControl
{
    private ModPageViewModel? _page;

    public ModIdentityView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_page is not null)
            {
                _page.OpenPage = null;
            }

            _page = DataContext as ModPageViewModel;
            if (_page is not null)
            {
                _page.OpenPage = page => BrowserLink.OpenAsync(this, page);
            }
        };
    }

    public event EventHandler? CreditsShown;

    private void OnShowCredits(object? sender, RoutedEventArgs e) => CreditsShown?.Invoke(this, EventArgs.Empty);
}
