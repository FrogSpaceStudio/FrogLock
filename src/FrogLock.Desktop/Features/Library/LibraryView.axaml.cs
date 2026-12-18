using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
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
                ShowSelecting();
            }
        };
        RowsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerReleasedEvent, OnCardReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        PageView.AddHandler(KeyDownEvent, OnPageKeyDown, RoutingStrategies.Bubble);
        ConfirmationPanel.AddHandler(KeyDownEvent, OnConfirmationKeyDown, RoutingStrategies.Bubble);

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        AttachedToVisualTree += (_, _) =>
        {
            if (_library?.SelectedRow is { } selected && _library.IsGridShown)
            {
                RowsList.ScrollIntoView(selected);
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

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (_library is { IsPageOpen: true } library && (e.Key == Key.Escape || (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt)))
        {
            library.ClosePageCommand.Execute(null);
            e.Handled = true;
        }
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
            case nameof(LibraryViewModel.IsPageOpen):
                Dispatcher.UIThread.Post(() =>
                {
                    if (_library?.IsPageOpen == true)
                    {
                        PageView.Offset = default;
                        BackButton.Focus(NavigationMethod.Tab);
                    }
                    else
                    {
                        FocusCurrentRow();
                    }
                }, DispatcherPriority.Loaded);
                break;
            case nameof(LibraryViewModel.IsSelecting):
                ShowSelecting();
                break;
        }
    }

    private void ShowSelecting()
    {
        var selecting = _library?.IsSelecting == true;
        Classes.Set(Selecting, selecting);
        RowsList.SelectionMode = selecting ? SelectionMode.Multiple | SelectionMode.Toggle : SelectionMode.Multiple;
    }

    private void FocusAfterConfirmation()
    {
        if (_library is { IsBusy: true } or { Outcome: not null } && FocusOrder.FocusFirst(OutcomePanel))
        {
            return;
        }

        if (_library?.IsPageOpen == true)
        {
            BackButton.Focus(NavigationMethod.Tab);
            return;
        }

        FocusCurrentRow();
    }

    private void FocusCurrentRow()
    {
        if (_library?.SelectedRow is { } row)
        {
            RowsList.ScrollIntoView(row);
            if (RowsList.ContainerFromItem(row) is { } container)
            {
                container.Focus(NavigationMethod.Tab);
                return;
            }
        }

        RowsList.Focus(NavigationMethod.Tab);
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
