using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryView : UserControl
{
    private const string DetailsOpen = "details-open";

    private double? _clampedTo;

    private static FilePickerFileType Mods => new(Strings.Library_ModsZip7zVpk)
    {
        Patterns = [.. LibraryViewModel.ModExtensions.Select(extension => "*" + extension)],
    };

    private LibraryViewModel? _library;

    public LibraryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_library is not null)
            {
                _library.PropertyChanged -= OnLibraryChanged;
            }

            _library = DataContext as LibraryViewModel;
            if (_library is not null)
            {
                _library.PickFiles = PickFilesAsync;
                _library.PropertyChanged += OnLibraryChanged;
            }
        };
        RowsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerReleasedEvent, OnRowReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        DetailsRegion.AddHandler(KeyDownEvent, OnDetailsKeyDown, RoutingStrategies.Bubble);
        DetailsRegion.AddHandler(LostFocusEvent, OnDetailsLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        Workspace.AddHandler(GotFocusEvent, OnWorkspaceGotFocus, RoutingStrategies.Bubble);
        ConfirmationPanel.AddHandler(KeyDownEvent, OnConfirmationKeyDown, RoutingStrategies.Bubble);
        FilterTray.Attach(FiltersButton, FilterPanel, StatusOptionsList, HeroOptionsList, OriginOptionsList);

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Splitter.DragCompleted += (_, _) => OnSplitterMoved();
        Splitter.KeyUp += (_, _) => OnSplitterMoved();
        Workspace.SizeChanged += (_, _) => ArrangeDetailsColumn();

        AttachedToVisualTree += (_, _) =>
        {
            ArrangeDetailsColumn();

            if (_library?.SelectedRow is { } selected)
            {
                RowsList.ScrollIntoView(selected);
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            RememberDetailsWidth();
        };
    }

    public bool IsDetailsOpen => Classes.Contains(DetailsOpen);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowLayout.ModeProperty)
        {
            if (WindowLayout.GetMode(this) == LayoutMode.Wide)
            {
                Classes.Set(DetailsOpen, false);
            }

            ArrangeDetailsColumn();
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_library is not { } library || e.Source is not ListBoxItem { DataContext: LibraryRow row })
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Space, KeyModifiers.None):
                library.ToggleSelectedCommand.Execute(row);
                e.Handled = true;
                break;
            case (Key.Space, KeyModifiers.Control):
                library.ToggleSelection(row);
                e.Handled = true;
                break;
            case (Key.Enter, KeyModifiers.None):
                if (!library.Selection.SelectedItems.Contains(row))
                {
                    library.SelectedRow = row;
                }

                OpenDetails();
                e.Handled = true;
                break;
            case (Key.Delete, KeyModifiers.None):
                library.RemoveSelectionCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left
            && e.KeyModifiers == KeyModifiers.None
            && e.Source is Visual source
            && source.FindAncestorOfType<CheckBox>(includeSelf: true) is null
            && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null
            && WindowLayout.GetMode(this) != LayoutMode.Wide)
        {
            Classes.Set(DetailsOpen, true);
        }
    }

    private void OnWorkspaceGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (IsDetailsOpen && e.Source is Visual source
            && !DetailsRegion.IsVisualAncestorOf(source) && source != DetailsRegion
            && !RowsList.IsVisualAncestorOf(source) && source != RowsList)
        {
            Classes.Set(DetailsOpen, false);
        }
    }

    private void OpenDetails()
    {
        Classes.Set(DetailsOpen, true);
        Dispatcher.UIThread.Post(() => FocusOrder.FocusFirst(DetailsRegion), DispatcherPriority.Loaded);
    }

    private void OnCloseDetailsClick(object? sender, RoutedEventArgs e) => CloseDetails();

    private void OnDetailsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseDetails();
            e.Handled = true;
        }
    }

    private void OnDetailsLostFocus(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (Classes.Contains(DetailsOpen) || DetailsRegion.IsEffectivelyVisible)
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null && PanelTabs.SelectedItem is { } tab)
            {
                PanelTabs.ContainerFromItem(tab)?.Focus(NavigationMethod.Tab);
            }
        }
    }, DispatcherPriority.Loaded);

    private void CloseDetails()
    {
        Classes.Set(DetailsOpen, false);
        FocusCurrentRow();
    }

    private void OnConfirmationKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _library is { } library)
        {
            library.CancelConfirmationCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LibraryViewModel.Confirmation) when _library?.Confirmation is not null:
                Dispatcher.UIThread.Post(() => ConfirmationBody.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.Confirmation):
                Dispatcher.UIThread.Post(FocusAfterConfirmation, DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.SelectedRow):
                if (_library?.SelectedRow is null)
                {
                    Classes.Set(DetailsOpen, false);
                }

                ArrangeDetailsColumn();
                break;
        }
    }

    private void FocusAfterConfirmation()
    {
        if (_library is { IsBusy: true } or { Outcome: not null } && FocusOrder.FocusFirst(OutcomePanel))
        {
            return;
        }

        FocusCurrentRow();
    }

    private void FocusCurrentRow()
    {
        if (_library?.SelectedRow is { } row && RowsList.ContainerFromItem(row) is { } container)
        {
            container.Focus(NavigationMethod.Tab);
        }
        else
        {
            RowsList.Focus(NavigationMethod.Tab);
        }
    }

    private void ArrangeDetailsColumn()
    {
        if (TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        var (list, panel) = (Workspace.ColumnDefinitions[0], Workspace.ColumnDefinitions[2]);
        var wide = WindowLayout.GetMode(this) == LayoutMode.Wide;
        if (wide && _library is not { HasSelection: true })
        {
            RememberDetailsWidth();
            _clampedTo = null;
            list.MinWidth = 0;
            panel.MinWidth = 0;
            panel.Width = new GridLength(0);
            return;
        }

        var smallest = (double)this.FindResource("DetailsPanelMinWidth")!;
        var preferred = _library?.DetailsWidth ?? ((GridLength)this.FindResource("DetailsPanelWidth")!).Value;
        panel.MinWidth = smallest;
        if (!wide || Workspace.Bounds.Width <= 0)
        {
            _clampedTo = null;
            list.MinWidth = 0;
            SetPanelWidth(panel, preferred);
            return;
        }

        var listSmallest = (double)this.FindResource("LibraryListMinWidth")!;
        var beside = Workspace.Bounds.Width - (double)this.FindResource("SplitterWidth")!;
        var width = Math.Max(smallest, Math.Min(preferred, beside - listSmallest));
        _clampedTo = width < preferred ? width : null;
        list.MinWidth = listSmallest;
        SetPanelWidth(panel, width);
    }

    private static void SetPanelWidth(ColumnDefinition panel, double width)
    {
        if (!panel.Width.IsAbsolute || Math.Abs(panel.Width.Value - width) > 0.5)
        {
            panel.Width = new GridLength(width);
        }
    }

    private void OnSplitterMoved()
    {
        _clampedTo = null;
        RememberDetailsWidth();
        ArrangeDetailsColumn();
    }

    private void RememberDetailsWidth()
    {
        if (_library is not null && Workspace.ColumnDefinitions[2].Width is { IsAbsolute: true, Value: > 0 } width
            && (_clampedTo is not { } clamped || Math.Abs(width.Value - clamped) > 0.5))
        {
            _library.DetailsWidth = width.Value;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = _library?.ImportDroppedCommand.CanExecute(null) == true && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        OnDragOver(sender, e);
        if (e.DragEffects == DragDropEffects.Copy && e.DataTransfer.TryGetFiles() is { Length: > 0 } items)
        {
            _library!.ImportDroppedCommand.Execute((IReadOnlyList<string>)[.. items.Select(item => item.TryGetLocalPath() ?? item.Name)]);
        }
    }

    private async Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Library_AddLocalFile,
            AllowMultiple = true,
            FileTypeFilter = [Mods],
        });
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }
}
