using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.ModFiles;

public sealed partial class ModFilesView : UserControl
{
    private (Control Control, FileTile Tile, Guid? Variant)? _held;

    private bool _awaitsTiles;

    public ModFilesView()
    {
        InitializeComponent();
        TilesList.AddHandler(GotFocusEvent, OnTileFocused);
        TilesList.AddHandler(Button.ClickEvent, OnClicked);
        TilesList.ContainerPrepared += (_, _) =>
        {
            if (_awaitsTiles)
            {
                _awaitsTiles = false;
                Dispatcher.UIThread.Post(GoToTiles, DispatcherPriority.Loaded);
            }
        };
        TilesList.ItemsView.CollectionChanged += (_, e) => _awaitsTiles &= e.Action != NotifyCollectionChangedAction.Reset;
    }

    public static IValueConverter SpanOf { get; } = new FuncValueConverter<int, int>(variants => variants > 0 ? 2 : 1);

    public static IValueConverter IsBehind { get; } = new FuncValueConverter<int, bool>(rank => rank > 1);

    public static IValueConverter IsOnItsWay { get; } = new FuncValueConverter<FileTileState, bool>(state =>
        state is FileTileState.Queued or FileTileState.Downloading or FileTileState.Waiting);

    public static IValueConverter AlsoAsksReview { get; } = new FuncValueConverter<FileTileState, bool>(state =>
        state is FileTileState.ChosenToReview or FileTileState.ChosenBlocked);

    public static IValueConverter OnlyAsksReview { get; } = new FuncValueConverter<FileTileState, bool>(state =>
        state is FileTileState.ToReview or FileTileState.Blocked);

    public static IValueConverter KindOf { get; } = new FuncValueConverter<FileTileState, StatusKind>(state => state switch
    {
        FileTileState.InUse => StatusKind.Applied,
        FileTileState.Chosen => StatusKind.Unmounted,
        FileTileState.Queued or FileTileState.Waiting => StatusKind.Unchecked,
        FileTileState.Downloading => StatusKind.InProgress,
        FileTileState.Failed => StatusKind.Failed,
        FileTileState.ToReview or FileTileState.ChosenToReview or FileTileState.Blocked or FileTileState.ChosenBlocked => StatusKind.ReviewRequired,
        FileTileState.MissingPart => StatusKind.MissingContent,
        _ => StatusKind.Prepared,
    });

    public static IValueConverter Announces { get; } = new FuncValueConverter<FileTileState, AutomationLiveSetting>(state =>
        state == FileTileState.Downloading ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);

    internal void GoToTiles()
    {
        _awaitsTiles = TilesList.ItemCount == 0;
        this.BringIntoView();
        if (!_awaitsTiles && TilesList.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(box => box.IsEffectivelyVisible && box.IsEffectivelyEnabled)
            ?.Focus(NavigationMethod.Tab) != true)
        {
            FocusOrder.FocusFirst(TilesList);
        }
    }

    internal bool ReturnToTile() => _held is { } held && FocusTile(held.Tile, held.Variant);

    private void OnTileFocused(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Control control || TileOf(control) is not { } tile)
        {
            return;
        }

        if (_held is { } before)
        {
            before.Control.LostFocus -= OnHeldLost;
            before.Control.DetachedFromVisualTree -= OnHeldGone;
        }

        _held = (control, tile, (control.DataContext as VariantRow)?.SetId);
        control.LostFocus += OnHeldLost;
        control.DetachedFromVisualTree += OnHeldGone;
    }

    private void OnHeldLost(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded);

    private void OnHeldGone(object? sender, VisualTreeAttachmentEventArgs e) => Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded);

    private void RecoverFocus()
    {
        if (_held is not { } held || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { FocusManager: { } focus } window || focus.GetFocusedElement() is not null
            || held.Control is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && held.Control.IsAttachedToVisualTree())
        {
            return;
        }

        if (window.Classes.Contains(FocusRing.Keyboard))
        {
            Return();
        }
        else
        {
            FocusOrder.InPlace(this, Return);
        }

        void Return()
        {
            if (!ReturnToTile())
            {
                FocusOrder.FocusNear(TilesList.ContainerFromItem(held.Tile) ?? TilesList);
            }
        }
    }

    private bool FocusTile(FileTile tile, Guid? variant) =>
        TilesList.ContainerFromItem(tile) is { IsEffectivelyVisible: true } container
        && (container.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(box => box.IsEffectivelyVisible && box.IsEffectivelyEnabled
                && (variant is null || (box.DataContext as VariantRow)?.SetId == variant))?.Focus(NavigationMethod.Tab) == true
            || FocusOrder.FocusFirst(container));

    private static void OnClicked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is CheckBox box)
        {
            box.SetCurrentValue(ToggleButton.IsCheckedProperty, box.DataContext is FileTile { IsOn: true } or VariantRow { IsOn: true });
        }
    }

    private static FileTile? TileOf(Control control) =>
        control.GetSelfAndVisualAncestors().OfType<Control>().Select(part => part.DataContext).OfType<FileTile>().FirstOrDefault();
}
