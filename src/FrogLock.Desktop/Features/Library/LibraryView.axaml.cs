using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryView : UserControl
{
    private const string Selecting = "selecting";

    private const string HasPicked = "has-picked";

    private const string Roomless = "roomless";

    private const string PageFits = "page-fits";

    private Control? _bulkFocus;
    private bool _cardHadFocus;

    public static readonly DirectProperty<LibraryView, double> BulkRoomProperty =
        AvaloniaProperty.RegisterDirect<LibraryView, double>(nameof(BulkRoom), view => view.BulkRoom);

    private double _bulkRoom;

    public double BulkRoom
    {
        get => _bulkRoom;
        private set => SetAndRaise(BulkRoomProperty, ref _bulkRoom, value);
    }

    private static FilePickerFileType Mods => new(Strings.Library_ModsZip7zVpk)
    {
        Patterns = [.. LibraryViewModel.ModExtensions.Select(extension => "*" + extension)],
    };

    private LibraryViewModel? _library;
    private readonly LoadOrderMotion _motion;

    private bool _refocus;

    public LibraryView()
    {
        InitializeComponent();
        _motion = new LoadOrderMotion(LoadOrderList, LiftedRow, () => _library);
        DataContextChanged += (_, _) =>
        {
            if (_library is not null)
            {
                _library.PropertyChanged -= OnLibraryChanged;
                _library.Moved -= OnMoved;
                _library.FilesRequested -= OnFilesRequested;
                _library.Rows.Rearranging -= _motion.Remember;
                _library.Rows.Rearranged -= _motion.Slide;
                _library.Rows.Rearranging -= RememberFocus;
                _library.Rows.Rearranged -= RecoverFocus;
            }

            _library = DataContext as LibraryViewModel;
            if (_library is not null)
            {
                _library.PickFiles = PickFilesAsync;
                _library.PropertyChanged += OnLibraryChanged;
                _library.Moved += OnMoved;
                _library.FilesRequested += OnFilesRequested;
                _library.Rows.Rearranging += _motion.Remember;
                _library.Rows.Rearranged += _motion.Slide;
                _library.Rows.Rearranging += RememberFocus;
                _library.Rows.Rearranged += RecoverFocus;
                _motion.Query = _library.Query;
                ShowSelecting();
            }
        };
        RowsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerReleasedEvent, OnCardReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        LoadOrderList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        LoadOrderList.AddHandler(PointerReleasedEvent, OnCardReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        ConfirmationPanel.AddHandler(KeyDownEvent, OnConfirmationKeyDown, RoutingStrategies.Bubble);
        ListArea.AddHandler(KeyDownEvent, OnSelectingKeyDown, RoutingStrategies.Bubble);
        BulkBar.SizeChanged += (_, _) => ShowBulkRoom();
        ListArea.SizeChanged += (_, _) => ShowRule();
        PageScroll.SizeChanged += (_, _) => ShowRoom();
        HeadStack.SizeChanged += (_, _) => ShowRoom();
        FootStack.SizeChanged += (_, _) => ShowRoom();
        BulkBar.AddHandler(PointerWheelChangedEvent, OnBarWheel, RoutingStrategies.Bubble);
        RowsList.AddHandler(PointerPressedEvent, (_, _) => HoldView(true), RoutingStrategies.Tunnel, handledEventsToo: true);
        RowsList.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => HoldView(false), DispatcherPriority.Background),
            RoutingStrategies.Bubble, handledEventsToo: true);
        RowsList.AddHandler(PointerCaptureLostEvent, (_, _) => Dispatcher.UIThread.Post(() => HoldView(false), DispatcherPriority.Background),
            RoutingStrategies.Direct, handledEventsToo: true);
        SelectVisibleButton.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!SelectVisibleButton.IsEffectivelyVisible)
            {
                ExitSelectionButton.Focus(NavigationMethod.Tab);
            }
        }, DispatcherPriority.Loaded);

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        AttachedToVisualTree += (_, _) =>
        {
            if (_library?.SelectedRow is { } selected && _library.IsGridShown)
            {
                (_library.IsListView ? LoadOrderList : RowsList).ScrollIntoView(selected);
            }
        };
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_library is not { } library || e.Source is not ListBoxItem { DataContext: LibraryRow row })
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Up, KeyModifiers.Alt) when library.ShowsList:
                _refocus = row.CanGoUp;
                library.MoveUpCommand.Execute(row);
                e.Handled = true;
                break;
            case (Key.Down, KeyModifiers.Alt) when library.ShowsList:
                _refocus = row.CanGoDown;
                library.MoveDownCommand.Execute(row);
                e.Handled = true;
                break;
            case (Key.Escape, _) when _motion.IsDragging:
                _motion.Cancel();
                e.Handled = true;
                break;
            case (Key.Space, KeyModifiers.None) when library.IsSelecting:
                library.ToggleSelection(row);
                e.Handled = true;
                break;
            case (Key.Space, KeyModifiers.None):
                library.ToggleSelectedCommand.Execute(row);
                e.Handled = true;
                break;
            case (Key.Space, KeyModifiers.Control):
                library.ToggleSelection(row);
                e.Handled = true;
                break;
            case (Key.Enter, KeyModifiers.None) when library.IsSelecting:
                library.ToggleSelection(row);
                e.Handled = true;
                break;
            case (Key.Enter, KeyModifiers.None):
                library.OpenPageCommand.Execute(row);
                e.Handled = true;
                break;
            case (Key.Delete, KeyModifiers.None):
                if (library.Selection.Count == 0)
                {
                    library.SelectedRow = row;
                }

                library.RemoveSelectionCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_library is { IsSelecting: false } library
            && e.InitialPressMouseButton == MouseButton.Left
            && e.KeyModifiers == KeyModifiers.None
            && e.Source is Visual source
            && source.FindAncestorOfType<Button>(includeSelf: true) is null
            && source.FindAncestorOfType<CheckBox>(includeSelf: true) is null
            && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: LibraryRow row })
        {
            library.OpenPageCommand.Execute(row);
        }
    }

    private void OnMoved(LibraryRow row)
    {
        var refocus = _refocus;
        _refocus = false;
        if (_library?.ShowsList != true)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            _motion.Remember();
            LoadOrderList.ScrollIntoView(row);
            _motion.Slide();
            if (refocus && LoadOrderList.ContainerFromItem(row) is { } container)
            {
                container.Focus(NavigationMethod.Directional);
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnFilesRequested() => Dispatcher.UIThread.Post(Page.GoToFiles, DispatcherPriority.Loaded);

    private void OnConfirmationKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _library is { } library)
        {
            library.CancelConfirmationCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSelectingKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled && _library is { ShowsBulkBar: true } library)
        {
            library.ToggleSelectingCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ShowBulkRoom()
    {
        BulkRoom = _library?.ShowsBulkBar == true && BulkBar.Bounds.Height > 0
            ? BulkBar.Bounds.Height + BulkBar.Margin.Top + BulkBar.Margin.Bottom
            : 0;
        ShowRule();
        ShowRoom();
    }

    private void ShowRule()
    {
        if (BulkBar.Child is not WrapPanel line || !BulkBar.IsVisible)
        {
            return;
        }

        var shown = line.Children.Where(child => child.IsVisible && child != BulkRule).ToList();
        var oneLine = shown.Sum(child => child.DesiredSize.Width) + (shown.Count * line.ItemSpacing) + BulkRule.Width + BulkRule.Margin.Left + BulkRule.Margin.Right;
        var room = ListArea.Bounds.Width - BulkBar.Margin.Left - BulkBar.Margin.Right - BulkBar.Padding.Left - BulkBar.Padding.Right
            - BulkBar.BorderThickness.Left - BulkBar.BorderThickness.Right;
        BulkRule.IsVisible = oneLine <= room;
    }

    private void ShowRoom()
    {
        var left = PageScroll.Viewport.Height - HeadStack.Bounds.Height - FootStack.Bounds.Height - (2 * PageGrid.RowSpacing);
        var needed = BulkRoom + (this.FindResource("LibraryCardHeight") as double? ?? 0);
        Classes.Set(Roomless, BulkRoom > 0 && left < needed);
        Classes.Set(PageFits, _library?.IsPageOpen == true && left >= (this.FindResource("FileTileCompactHeight") as double? ?? 0));
    }

    private void OnBarWheel(object? sender, PointerWheelEventArgs e)
    {
        if (RowsList.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault() is { } presenter)
        {
            presenter.RaiseEvent(new PointerWheelEventArgs(presenter, e.Pointer, (Visual)TopLevel.GetTopLevel(this)!, e.GetPosition(TopLevel.GetTopLevel(this)),
                e.Timestamp, e.Properties, e.KeyModifiers, e.Delta) { RoutedEvent = PointerWheelChangedEvent });
            e.Handled = true;
        }
    }

    private void HoldView(bool hold)
    {
        if (RowsList.ItemsPanelRoot is Controls.CardGridPanel grid)
        {
            grid.HoldsView = hold && _library?.IsSelecting == true;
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
            case nameof(LibraryViewModel.IsPageOpen):
                ShowRoom();
                Dispatcher.UIThread.Post(() =>
                {
                    if (_library?.IsPageOpen == true)
                    {
                        Page.Open();
                    }
                    else
                    {
                        FocusCurrentRow();
                    }
                }, DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.ReviewedFile) when _library is { IsPageOpen: true, ReviewedFile: not null }:
                Dispatcher.UIThread.Post(Page.ShowReview, DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.IsSelecting):
                ShowSelecting();
                if (_library?.IsSelecting == true)
                {
                    Dispatcher.UIThread.Post(() => Workspace.BringIntoView(), DispatcherPriority.Loaded);
                }
                else if (BulkBar.IsKeyboardFocusWithin)
                {
                    var row = _library?.SelectedRow;
                    Dispatcher.UIThread.Post(() => FocusCardInView(row), DispatcherPriority.Loaded);
                }

                break;
            case nameof(LibraryViewModel.SelectionCount):
                Classes.Set(HasPicked, _library?.SelectionCount > 0);
                break;
            case nameof(LibraryViewModel.ShowsBulkBar):
                ShowBulkRoom();
                break;
            case nameof(LibraryViewModel.IsBusy) when _library?.IsBusy == true:
                _bulkFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused && BulkBar.IsVisualAncestorOf(focused) ? focused : null;
                break;
            case nameof(LibraryViewModel.IsBusy) when _bulkFocus is { } button:
                _bulkFocus = null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!(button.IsEffectivelyVisible && button.IsEffectivelyEnabled && button.Focus(NavigationMethod.Tab)))
                    {
                        FocusAfterConfirmation();
                    }
                }, DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.Query):
                _motion.Query = _library?.Query;
                break;
        }
    }

    private void ShowSelecting()
    {
        var selecting = _library?.IsSelecting == true;
        Classes.Set(Selecting, selecting);
        Classes.Set(HasPicked, _library?.SelectionCount > 0);
        RowsList.SelectionMode = selecting ? SelectionMode.Multiple | SelectionMode.Toggle : SelectionMode.Multiple;
    }

    private void FocusCardInView(LibraryRow? row) =>
        ((row is null ? null : RowsList.ContainerFromItem(row)) ?? RowsList.GetRealizedContainers().FirstOrDefault())?.Focus(NavigationMethod.Tab);

    private void FocusAfterConfirmation()
    {
        if (_library?.Outcome?.HasFailures == true && FocusOrder.FocusFirst(BulkFailures))
        {
            return;
        }

        if (_library?.IsPageOpen == true)
        {
            Page.ReturnToRemove();
            return;
        }

        FocusCurrentRow();
    }

    private void RememberFocus() => _cardHadFocus = RowsList.IsKeyboardFocusWithin || LoadOrderList.IsKeyboardFocusWithin;

    private void RecoverFocus()
    {
        if (!_cardHadFocus)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Visual { IsEffectivelyVisible: false })
            {
                (_library?.IsListView == true ? LoadOrderList : RowsList).GetRealizedContainers().FirstOrDefault()?.Focus(NavigationMethod.Tab);
            }
        }, DispatcherPriority.Loaded);
    }

    private void FocusCurrentRow()
    {
        var list = _library?.IsListView == true ? LoadOrderList : RowsList;
        if (_library?.SelectedRow is { } row)
        {
            list.ScrollIntoView(row);
            if (list.ContainerFromItem(row)?.Focus(NavigationMethod.Tab) == true)
            {
                return;
            }
        }

        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Visual { IsEffectivelyVisible: false }
            && list.GetRealizedContainers().FirstOrDefault()?.Focus(NavigationMethod.Tab) != true)
        {
            FocusOrder.FocusNear(list);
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
