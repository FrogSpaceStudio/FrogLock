using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class SettingsView : UserControl
{
    private SettingsViewModel? _settings;

    public SettingsView()
    {
        InitializeComponent();
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_settings is not null)
            {
                _settings.RevealRequested -= OnRevealRequested;
                _settings.OpenFolder = null;
            }

            _settings = DataContext as SettingsViewModel;
            if (_settings is not null)
            {
                _settings.RevealRequested += OnRevealRequested;
                _settings.OpenFolder = OpenFolderAsync;
            }
        };
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_settings is null || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key == Key.Enter && _settings.Results.Count > 0)
        {
            _settings.RevealFirstCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _settings.IsSearching)
        {
            _settings.ClearSearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRevealRequested(SettingItem item) => Dispatcher.UIThread.Post(() =>
    {
        if (SectionItems.ContainerFromItem(item) is not Control container)
        {
            return;
        }

        if (!FocusOrder.FocusFirst(container))
        {
            container.GetVisualDescendants().OfType<Border>().FirstOrDefault(border => border.Name == "Frame")?.Focus(NavigationMethod.Tab);
        }

        container.BringIntoView();
    }, DispatcherPriority.Loaded);

    private async Task OpenFolderAsync(string folder)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher && Directory.Exists(folder))
        {
            await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        }
    }
}
