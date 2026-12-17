using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Profiles;

public sealed partial class ProfilesView : UserControl
{
    private ProfilesViewModel? _profiles;

    public ProfilesView()
    {
        InitializeComponent();
        ProfilesList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        NameBox.AddHandler(KeyDownEvent, OnNameKeyDown, RoutingStrategies.Tunnel);
        DeleteRegion.AddHandler(KeyDownEvent, OnDeleteKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_profiles is not null)
            {
                _profiles.PropertyChanged -= OnProfilesChanged;
                _profiles.Rows.CollectionChanged -= OnRowsChanged;
            }

            _profiles = DataContext as ProfilesViewModel;
            if (_profiles is not null)
            {
                _profiles.PropertyChanged += OnProfilesChanged;
                _profiles.Rows.CollectionChanged += OnRowsChanged;
            }
        };
    }

    private void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_profiles is null || e.Source is not ListBoxItem || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.F2:
                _profiles.StartRenameCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete:
                _profiles.StartDeleteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                Shell.FocusOrder.FocusFirst(DetailRegion);
                e.Handled = true;
                break;
        }
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (_profiles is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            _profiles.ConfirmNameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _profiles.CancelEditingCommand.Execute(null);
            ProfilesList.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }

    private void OnDeleteKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _profiles is not null)
        {
            _profiles.CancelDeleteCommand.Execute(null);
            ProfilesList.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }

    private void OnProfilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProfilesViewModel.IsEditingName))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_profiles is { IsEditingName: true })
                {
                    NameBox.Focus(NavigationMethod.Tab);
                    NameBox.SelectAll();
                }
                else
                {
                    ReturnFocus();
                }
            }, DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(ProfilesViewModel.IsConfirmingDelete))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_profiles is { IsConfirmingDelete: true })
                {
                    Shell.FocusOrder.FocusFirst(DeleteRegion);
                }
                else
                {
                    ReturnFocus();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void ReturnFocus()
    {
        if (!this.IsAttachedToVisualTree()
            || (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused && focused.IsAttachedToVisualTree()))
        {
            return;
        }

        if (ProfilesList.SelectedItem is { } selected && ProfilesList.ContainerFromItem(selected) is { } row)
        {
            row.Focus(NavigationMethod.Tab);
        }
        else
        {
            ProfilesList.Focus(NavigationMethod.Tab);
        }
    }
}
