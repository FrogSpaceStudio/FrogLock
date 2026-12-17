using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class FilePickerView : UserControl
{
    private FilePickerViewModel? _picker;

    private bool _refocus;

    public FilePickerView()
    {
        InitializeComponent();
        RowsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(TappedEvent, OnRowTapped);
        RowsList.AddHandler(DoubleTappedEvent, OnRowTapped);
        OrderList.AddHandler(KeyDownEvent, OnOrderKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Dispatcher.UIThread.Post(() => TitleFocus.Focus(NavigationMethod.Unspecified), DispatcherPriority.Background);
    }

    private void OnRowTapped(object? sender, RoutedEventArgs e)
    {
        if (_picker is { } picker && e.Source is StyledElement { DataContext: PickerRow { CanToggle: true } row })
        {
            picker.SelectedRow = row;
            picker.ToggleSelectedCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_picker is not null)
        {
            _picker.Moved -= OnMoved;
        }

        _picker = DataContext as FilePickerViewModel;
        if (_picker is not null)
        {
            _picker.Moved += OnMoved;
        }

        base.OnDataContextChanged(e);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && _picker is { } picker
            && e.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            picker.ToggleSelectedCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnOrderKeyDown(object? sender, KeyEventArgs e)
    {
        if (_picker is not { } picker || e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down))
        {
            return;
        }

        var command = e.Key == Key.Up ? picker.MoveUpCommand : picker.MoveDownCommand;
        _refocus = command.CanExecute(null);
        command.Execute(null);
        e.Handled = true;
    }

    private void OnMoved(PickerRow row)
    {
        var refocus = _refocus;
        _refocus = false;
        Dispatcher.UIThread.Post(() =>
        {
            OrderList.ScrollIntoView(row);
            if (refocus && OrderList.ContainerFromItem(row) is { } container)
            {
                container.Focus(NavigationMethod.Directional);
            }
        }, DispatcherPriority.Loaded);
    }
}
