using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Tools;

public sealed partial class ForeignFilesView : UserControl
{
    private ForeignFilesViewModel? _foreign;
    private GridLength? _detailsWidth;

    public ForeignFilesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_foreign is not null)
            {
                _foreign.PropertyChanged -= OnForeignChanged;
            }

            _foreign = DataContext as ForeignFilesViewModel;
            if (_foreign is not null)
            {
                _foreign.PickFolder = PickFolderAsync;
                _foreign.PropertyChanged += OnForeignChanged;
            }

            ArrangeDetailsColumn();
        };
        FilterTray.Attach(FiltersButton, FilterPanel, KindOptionsList, MountOptionsList);
        AttachedToVisualTree += (_, _) => ArrangeDetailsColumn();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowLayout.ModeProperty)
        {
            ArrangeDetailsColumn();
        }
    }

    private void OnForeignChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ForeignFilesViewModel.HasCurrent))
        {
            ArrangeDetailsColumn();
        }
    }

    private void ArrangeDetailsColumn()
    {
        if (TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        var column = Workspace.ColumnDefinitions[2];
        if (WindowLayout.GetMode(this) != LayoutMode.Narrow && _foreign is not { HasCurrent: true })
        {
            if (column.Width is { IsAbsolute: true, Value: > 0 } width)
            {
                _detailsWidth = width;
            }

            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }
        else if (column.Width.Value == 0)
        {
            column.MinWidth = (double)this.FindResource("DetailsPanelMinWidth")!;
            column.Width = _detailsWidth ?? (GridLength)this.FindResource("DetailsPanelWidth")!;
        }
    }

    private async Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.Tools_MoveOutChooseAFolder,
            AllowMultiple = false,
        });
        return folders.Select(folder => folder.TryGetLocalPath()).OfType<string>().FirstOrDefault();
    }
}
