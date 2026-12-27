using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class ConfigView : UserControl
{
    private ConfigViewModel? _config;

    private InputElement? _asker;

    public ConfigView()
    {
        InitializeComponent();
        foreach (var list in new[] { GroupsList, SettingsList, AdvancedList, ConfigsList, Results.List })
        {
            list.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
            list.Tapped += (_, e) => Open(e.Source as Visual);
            LongTable.ForgetHidden(list);
        }

        LongTable.ReachEveryRow(AdvancedRows);
        DetailRegion.AddHandler(KeyDownEvent, OnValueKeyDown, RoutingStrategies.Tunnel);
        DetailRegion.AddHandler(LostFocusEvent, (_, e) => ValueOf(e.Source)?.CommitValue(), RoutingStrategies.Bubble, handledEventsToo: true);
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        ClearSearchButton.Click += (_, _) => SearchBox.Focus();
        CustomBox.AddHandler(KeyDownEvent, OnCustomKeyDown, RoutingStrategies.Tunnel);
        KeyDown += OnKeyDown;
        DataContextChanged += (_, _) =>
        {
            if (_config is not null)
            {
                _config.PropertyChanged -= OnConfigChanged;
                _config.Search.PropertyChanged -= OnSearchChanged;
                (_config.OpenFolder, _config.OpenFile, _config.CopyText, _config.Performance.OpenLink, _config.FocusCustom, _config.ShowGroup) = (null, null, null, null, null, null);
            }

            _config = DataContext as ConfigViewModel;
            if (_config is not null)
            {
                _config.PropertyChanged += OnConfigChanged;
                _config.Search.PropertyChanged += OnSearchChanged;
                _config.OpenFolder = OpenFolderAsync;
                _config.OpenFile = OpenFileAsync;
                _config.CopyText = CopyAsync;
                _config.FocusCustom = () => Dispatcher.UIThread.Post(() => CustomBox.Focus(), DispatcherPriority.Loaded);
                _config.ShowGroup = page => Dispatcher.UIThread.Post(() => ScrollTo(page), DispatcherPriority.Loaded);
                _config.Performance.OpenLink = address => BrowserLink.OpenAsync(this, address);
                _config.IsOneColumn = WindowLayout.GetMode(this) != LayoutMode.Wide;
            }
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowLayout.ModeProperty && _config is not null)
        {
            _config.IsOneColumn = change.GetNewValue<LayoutMode>() != LayoutMode.Wide;
        }
    }

    private static ValueRow? ValueOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) is { DataContext: ValueRow row } ? row : null;

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is ListBoxItem)
        {
            Open(e.Source as Visual);
            var group = (e.Source as ListBoxItem)?.DataContext as ConfigGroup;
            Dispatcher.UIThread.Post(() => FocusOrder.FocusFirst(group is null ? DetailRegion : SectionOf(group.Page) ?? DetailRegion), DispatcherPriority.Loaded);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && sender == Results.List)
        {
            SearchBox.Focus();
            _config?.Search.Clear();
            e.Handled = true;
        }
    }

    private void Open(Visual? source)
    {
        switch (source?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext)
        {
            case ConfigGroup group:
                _config?.OpenPage(group.Page);
                break;
            case CommunityConfigRow config:
                _config?.OpenPage(config);
                break;
            case SettingResultRow result:
                _config?.OpenPage(result);
                break;
        }
    }

    private Control? SectionOf(ConfigPage page) =>
        _config is { IsEnginePage: true } config && config.Performance.Sections.FirstOrDefault(section => section.Page == page) is { } section ? EngineSections.ContainerFromItem(section) : null;

    private void ScrollTo(ConfigPage page)
    {
        var scroll = _config is { IsOneColumn: true } ? PageScroll : DetailScroll;
        if (page >= ConfigPage.EngineAdvanced)
        {
            scroll.Offset = default;
        }
        else if (SectionOf(page) is { IsEffectivelyVisible: true } section && section.TranslatePoint(default, scroll) is { } at)
        {
            scroll.Offset = page == ConfigPage.EngineCamera ? default : new Vector(0, scroll.Offset.Y + at.Y);
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _config is not { } config)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape when config.Search.Text.Length > 0:
                config.Search.Clear();
                e.Handled = true;
                break;
            case Key.Down:
                FocusList();
                e.Handled = true;
                break;
            case Key.Enter when config.Search is { ShowsResults: true, First: { } first }:
                config.OpenPage(first);
                Dispatcher.UIThread.Post(() => FocusOrder.FocusFirst(DetailRegion), DispatcherPriority.Loaded);
                e.Handled = true;
                break;
        }
    }

    private void OnSearchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingSearchViewModel.IsSearching))
        {
            Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
        }
    }

    private void OnValueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || ValueOf(e.Source) is not { } row)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                row.CommitValue();
                e.Handled = true;
                break;
            case Key.Escape:
                row.ResetValue();
                e.Handled = true;
                break;
            case Key.Up or Key.Down:
                e.Handled = row.Step(e.Key == Key.Up ? 1 : -1);
                break;
        }
    }

    private void OnCustomKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && _config is { } config && config.AddCustomCommand.CanExecute(null))
        {
            config.AddCustomCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled && _config is { } config)
        {
            if (config.AsksPermission)
            {
                config.NotNowCommand.Execute(null);
                e.Handled = true;
            }
            else if (config is { IsOneColumn: true, IsPageOpen: true })
            {
                config.ClosePageCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ConfigViewModel.AsksPermission) when _config is { AsksPermission: true }:
                _asker = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as InputElement;
                Dispatcher.UIThread.Post(() =>
                {
                    PermissionRegion.BringIntoView();
                    FocusOrder.FocusFirst(PermissionRegion);
                }, DispatcherPriority.Loaded);
                break;
            case nameof(ConfigViewModel.PermissionFailure) when _config is { PermissionFailure: not null }:
                Dispatcher.UIThread.Post(() =>
                {
                    PermissionRegion.BringIntoView();
                    AllowButton.Focus(NavigationMethod.Tab);
                }, DispatcherPriority.Loaded);
                break;
            case nameof(ConfigViewModel.PageTitle):
                DetailScroll.Offset = default;
                Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
                break;
            case nameof(ConfigViewModel.IsPageOpen) when _config is { ShowsList: false }:
                PageScroll.Offset = default;
                Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
                break;
            case nameof(ConfigViewModel.AsksPermission) or nameof(ConfigViewModel.ShowsPermission) or nameof(ConfigViewModel.IsPageOpen) or nameof(ConfigViewModel.Page) or nameof(ConfigViewModel.ShowsTurnAllOff)
                or nameof(ConfigViewModel.DecisionText) or nameof(ConfigViewModel.CanRetry):
                Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
                break;
        }
    }

    private void ReturnFocus()
    {
        var asker = _asker;
        _asker = _config is { AsksPermission: true } ? _asker : null;
        if (!this.IsAttachedToVisualTree() || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true })
        {
            return;
        }

        if (asker is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && asker.IsAttachedToVisualTree())
        {
            asker.Focus(NavigationMethod.Tab);
        }
        else if (_config is { ShowsList: false })
        {
            FocusOrder.FocusFirst(DetailRegion);
        }
        else
        {
            FocusList();
        }
    }

    private void FocusList()
    {
        var list = _config switch
        {
            { Search.ShowsResults: true } => Results.List,
            { IsEngine: true, Performance.IsMenu: false } => AdvancedList,
            { IsEngine: true } => SettingsList,
            { IsPresets: true } => ConfigsList,
            _ => GroupsList,
        };
        if (list.SelectedItem is { } selected && list.ContainerFromItem(selected) is { } row)
        {
            row.Focus(NavigationMethod.Tab);
        }
        else
        {
            FocusOrder.FocusFirst(ListArea);
        }
    }

    private async Task OpenFolderAsync(string folder)
    {
        var existing = Directory.Exists(folder) ? folder : Path.GetDirectoryName(folder)!;
        if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher && Directory.Exists(existing))
        {
            await OpenAsync(() => launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(existing)));
        }
    }

    private async Task OpenFileAsync(string file)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher && File.Exists(file))
        {
            await OpenAsync(() => launcher.LaunchFileInfoAsync(new FileInfo(file)));
        }
    }

    private static async Task OpenAsync(Func<Task> open)
    {
        try
        {
            await open();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
        }
    }

    private async Task CopyAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
