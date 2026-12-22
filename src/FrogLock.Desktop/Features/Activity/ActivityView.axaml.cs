using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Activity;

public sealed partial class ActivityView : UserControl
{
    private ActivityViewModel? _activity;

    private Control? _last;

    private (DenseList List, object? Item, int At)? _row;

    private ItemCollection? _watched;

    public ActivityView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnRowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded), RoutingStrategies.Bubble, handledEventsToo: true);
        CurrentDownload.SizeChanged += (_, _) => FitHero();
        foreach (var list in (DenseList[])[QueueList, AttentionList, CompletedList])
        {
            list.LayoutUpdated += (_, _) =>
            {
                if (KeyboardNavigation.GetTabOnceActiveElement(list) is Visual active && (TopLevel.GetTopLevel(active) is null || !active.IsEffectivelyVisible))
                {
                    KeyboardNavigation.SetTabOnceActiveElement(list, null);
                }
            };
        }

        DataContextChanged += (_, _) =>
        {
            if (_activity is not null)
            {
                _activity.InProgress.CollectionChanged -= OnRowsChanged;
                _activity.Attention.CollectionChanged -= OnRowsChanged;
                _activity.Queue.CollectionChanged -= OnRowsChanged;
                _activity.Completed.CollectionChanged -= OnRowsChanged;
                _activity.AttentionRequested -= OnAttentionRequested;
            }

            _activity = DataContext as ActivityViewModel;
            if (_activity is not null)
            {
                _activity.InProgress.CollectionChanged += OnRowsChanged;
                _activity.Attention.CollectionChanged += OnRowsChanged;
                _activity.Queue.CollectionChanged += OnRowsChanged;
                _activity.Completed.CollectionChanged += OnRowsChanged;
                _activity.AttentionRequested += OnAttentionRequested;
            }
        };
    }

    public static FuncValueConverter<bool, double, double> ColumnCap { get; } = new((isDownloads, cap) => isDownloads ? double.PositiveInfinity : cap);

    private static void OnRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || RowOf(e.Source) is not { } row)
        {
            return;
        }

        var step = e.KeyModifiers switch { KeyModifiers.None => 1, KeyModifiers.Shift => -1, _ => 0 };
        if (step == 0)
        {
            return;
        }

        List<Control> stops = [row, .. row.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled)];
        var at = stops.FindIndex(stop => stop == e.Source);
        var next = at + step;
        if (at >= 0 && next >= 0 && next < stops.Count)
        {
            stops[next].Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }

    private static ListBoxItem? RowOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } row && row.FindAncestorOfType<DenseList>() is not null ? row : null;

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        _last = e.Source as Control;
        var row = RowOf(_last);
        var list = row?.FindAncestorOfType<DenseList>();
        _row = row is null || list is null ? null : (list, row.DataContext, list.IndexFromContainer(row));
        if (_watched != list?.Items)
        {
            if (_watched is not null)
            {
                _watched.CollectionChanged -= OnWatchedChanged;
            }

            _watched = list?.Items;
            if (_watched is not null)
            {
                _watched.CollectionChanged += OnWatchedChanged;
            }
        }
        if (_last is Button && row is not null && (list == InProgressList || list == GameAttentionList))
        {
            list.SelectedItem = row.DataContext;
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);

    private void OnWatchedChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_row is { } row && row.List.Items.IndexOf(row.Item) is var at and >= 0)
        {
            _row = row with { At = at };
        }

        Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
    }

    private void OnAttentionRequested()
    {
        AttentionSection.BringIntoView();
        FocusRow(AttentionList, 0);
    }

    private void FitHero()
    {
        var scale = this.FindResource("FontSizeLabel") is double size ? size / 13 : 1;
        Hero.Classes.Set("stacked", CurrentDownload.Bounds.Width < (double)this.FindResource("DownloadHeroSideFrom")! * scale);
    }

    private void ReturnFocus()
    {
        if (!this.IsAttachedToVisualTree())
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused && focused.IsAttachedToVisualTree())
        {
            if (focused != this && !this.IsVisualAncestorOf(focused))
            {
                (_last, _row) = (null, null);
            }

            return;
        }

        if (_last is not { } last)
        {
            return;
        }

        if (Views.IsEffectivelyVisible)
        {
            var list = InProgressList.IsEffectivelyVisible ? InProgressList : GameAttentionList.IsEffectivelyVisible ? GameAttentionList : null;
            if (list is null || !FocusRow(list, Math.Max(0, list.SelectedIndex)))
            {
                Views.ContainerFromIndex(Math.Max(0, Views.SelectedIndex))?.Focus(NavigationMethod.Tab);
            }

            return;
        }

        if (_row is { } row && row.List.IsEffectivelyVisible && row.List.ItemCount > 0)
        {
            var now = row.List.Items.IndexOf(row.Item);
            FocusRow(row.List, now >= 0 ? now : Math.Clamp(row.At, 0, row.List.ItemCount - 1));
            return;
        }

        if (!FocusOrder.FocusNear(last))
        {
            FocusOrder.FocusFirst(DownloadsLayout);
        }
    }

    private static bool FocusRow(DenseList list, int index)
    {
        if (list.ContainerFromIndex(index) is null)
        {
            list.ScrollIntoView(index);
        }

        return list.ContainerFromIndex(index)?.Focus(NavigationMethod.Tab) ?? false;
    }
}
