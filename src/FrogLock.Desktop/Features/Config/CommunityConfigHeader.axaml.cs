using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class CommunityConfigHeader : UserControl
{
    private CommunityConfigViewModel? _config;

    public CommunityConfigHeader()
    {
        InitializeComponent();
        NoticeRegion.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _config?.NotNowCommand.Execute(null);
                e.Handled = true;
            }
        };
        foreach (var button in new[] { ApplyButton, RemoveButton })
        {
            button.LostFocus += (_, _) =>
            {
                if (!button.IsVisible)
                {
                    Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
                }
            };
        }

        DataContextChanged += (_, _) =>
        {
            if (_config is not null)
            {
                _config.PropertyChanged -= OnConfigChanged;
            }

            _config = DataContext as CommunityConfigViewModel;
            if (_config is not null)
            {
                _config.PropertyChanged += OnConfigChanged;
            }
        };
    }

    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommunityConfigViewModel.Updates) && _config is { Updates: null })
        {
            Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);
        }

        if (e.PropertyName is not (nameof(CommunityConfigViewModel.AsksFirst) or nameof(CommunityConfigViewModel.ShowsApply)))
        {
            return;
        }

        if (NoticeRegion.IsKeyboardFocusWithin && ApplyButton.IsEffectivelyVisible)
        {
            ApplyButton.Focus(NavigationMethod.Tab);
        }
        else if (e.PropertyName == nameof(CommunityConfigViewModel.AsksFirst) && _config is { AsksFirst: true })
        {
            Dispatcher.UIThread.Post(() =>
            {
                NoticeRegion.BringIntoView();
                FocusOrder.FocusFirst(NoticeRegion);
            }, DispatcherPriority.Loaded);
        }
    }

    private void ReturnFocus()
    {
        if (_config is { AsksFirst: false } && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
        {
            FocusOrder.FocusFirst(Actions);
        }
    }
}
