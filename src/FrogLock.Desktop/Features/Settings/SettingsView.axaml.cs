using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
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
        KeyDown += OnKeyDown;
        GroupList.Tapped += (_, e) => PickGroup(e.Source);
        GroupList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        GroupList.AddHandler(KeyDownEvent, OnListArrow, RoutingStrategies.Tunnel);
        ClearSearchButton.Click += (_, _) => SearchBox.Focus();
        ClearFromResultsButton.Click += (_, _) => SearchBox.Focus();
        DataContextChanged += (_, _) =>
        {
            if (_settings is not null)
            {
                _settings.RevealRequested -= ShowRevealed;
                _settings.PropertyChanged -= OnSettingsChanged;
                _settings.OpenFolder = null;
            }

            _settings = DataContext as SettingsViewModel;
            if (_settings is not null)
            {
                _settings.IsOneColumn = WindowLayout.GetMode(this) != LayoutMode.Wide;
                _settings.RevealRequested += ShowRevealed;
                _settings.PropertyChanged += OnSettingsChanged;
                _settings.OpenFolder = OpenFolderAsync;
            }
        };
    }

    public static FuncValueConverter<string?, Geometry?> Drawing { get; } = new(key =>
        key is not null && Application.Current?.TryGetResource(key, null, out var drawing) == true ? drawing as Geometry : null);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowRevealed();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowLayout.ModeProperty && _settings is not null)
        {
            var hadFocus = IsKeyboardFocusWithin;
            var narrows = change.GetNewValue<LayoutMode>() != LayoutMode.Wide;
            if (narrows && HasFocusInPage())
            {
                _settings.StayOnPage();
            }

            _settings.IsOneColumn = narrows;
            if (hadFocus)
            {
                Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
            }
        }
    }

    private bool HasFocusInPage() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is ILogical focused
        && focused.GetSelfAndLogicalAncestors().Contains(PageArea);

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        var swaps = e.PropertyName == nameof(SettingsViewModel.IsPageOpen) && _settings is { IsOneColumn: true };
        if (swaps || e.PropertyName is nameof(SettingsViewModel.SelectedGroup) or nameof(SettingsViewModel.Search))
        {
            (DetailScroll.Offset, PageScroll.Offset) = (default, default);
        }

        if (swaps || (e.PropertyName == nameof(SettingsViewModel.SelectedGroup) && _settings is { IsOneColumn: true }))
        {
            Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
        }
    }

    private void ReturnFocus()
    {
        if (!this.IsAttachedToVisualTree() || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true })
        {
            return;
        }

        if (_settings is { ShowsList: true } settings)
        {
            GroupList.ContainerFromItem(settings.SelectedGroup)?.Focus(NavigationMethod.Tab);
        }
        else
        {
            FocusOrder.FocusFirst(PageArea);
        }
    }

    private void OnListArrow(object? sender, KeyEventArgs e)
    {
        if (_settings is not { IsOneColumn: true } || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } item)
        {
            return;
        }

        var from = GroupList.IndexFromContainer(item);
        int? to = e.Key switch
        {
            Key.Up => from - 1,
            Key.Down => from + 1,
            Key.Home => 0,
            Key.End => GroupList.ItemCount - 1,
            _ => null,
        };
        if (to is { } index)
        {
            GroupList.ContainerFromIndex(index)?.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }

    private void PickGroup(object? source)
    {
        if (_settings is { } settings && (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is SettingsGroup group)
        {
            settings.ListSelection = group;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Enter or Key.Space, KeyModifiers: KeyModifiers.None })
        {
            PickGroup(e.Source);
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None } && _settings is { Results.Count: > 0 } settings)
        {
            settings.RevealFirstCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is not { Key: Key.Escape, KeyModifiers: KeyModifiers.None, Handled: false })
        {
            return;
        }

        if (_settings is { IsSearching: true } searching)
        {
            searching.ClearSearchCommand.Execute(null);
            SearchBox.Focus();
            e.Handled = true;
        }
        else if (_settings is { IsOneColumn: true, IsPageOpen: true } open)
        {
            open.ClosePageCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ShowRevealed() => Dispatcher.UIThread.Post(() =>
    {
        if (!this.IsAttachedToVisualTree() || _settings?.TakeRevealed() is not { } item)
        {
            return;
        }

        UpdateLayout();
        if (_settings.IsDownloaded(item))
        {
            FocusOrder.FocusFirst(DownloadedMods);
            DownloadedMods.BringIntoView();
        }
        else if (PageItems.ContainerFromItem(item) is { } row && row.GetVisualDescendants().OfType<SettingItemView>().FirstOrDefault() is { } view)
        {
            view.FocusControl();
            row.BringIntoView(new Rect(row.Bounds.Size).Inflate((double)this.FindResource("Space4")!));
        }
    }, DispatcherPriority.Loaded);

    private async Task OpenFolderAsync(string folder)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher && Directory.Exists(folder))
        {
            await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        }
    }
}
