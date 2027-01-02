using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Features.Config;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class DownloadedModsView : UserControl
{
    private DownloadedModsViewModel? _mods;

    public DownloadedModsView()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
        AddHandler(KeyDownEvent, OnTab, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_mods is not null)
            {
                _mods.FocusRequested -= OnFocusRequested;
            }

            _mods = DataContext as DownloadedModsViewModel;
            if (_mods is not null)
            {
                _mods.FocusRequested += OnFocusRequested;
            }
        };
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Delete, KeyModifiers: KeyModifiers.None }
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is DownloadedModRow row && row.RemoveCommand.CanExecute(row))
        {
            row.RemoveCommand.Execute(row);
            e.Handled = true;
        }
    }

    private static void OnTab(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: DownloadedModRow } row)
        {
            return;
        }

        e.Handled = (e.KeyModifiers, e.Source == row) switch
        {
            (KeyModifiers.None, true) => row.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyEnabled)?.Focus(NavigationMethod.Tab) ?? false,
            (KeyModifiers.Shift, false) => row.Focus(NavigationMethod.Tab),
            _ => false,
        };
    }

    private void OnListAttached(object? sender, VisualTreeAttachmentEventArgs e) => LongTable.ForgetHidden((Control)sender!);

    private void OnFocusRequested(object target) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsEffectivelyVisible || !this.IsAttachedToVisualTree()
            || (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused and not TopLevel && !this.IsVisualAncestorOf(focused)))
        {
            return;
        }

        UpdateLayout();
        if (!(target is DownloadedModRow row ? FocusRow(row) : target is ModGroup group && FocusGroup(group)) && !FocusOrder.FocusFirst(this))
        {
            FocusOrder.FocusNear(this);
        }
    }, DispatcherPriority.Loaded);

    private bool FocusGroup(ModGroup group) =>
        GroupItems.ContainerFromItem(group)?.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault()?.Focus(NavigationMethod.Tab) ?? false;

    private bool FocusRow(DownloadedModRow row)
    {
        foreach (var list in GroupItems.GetVisualDescendants().OfType<ListBox>())
        {
            if (list.IsEffectivelyVisible && list.Items.Contains(row))
            {
                list.ScrollIntoView(row);
                return list.ContainerFromItem(row)?.Focus(NavigationMethod.Tab) ?? false;
            }
        }

        return false;
    }
}
