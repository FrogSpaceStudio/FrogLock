using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class OverlapsPanel : UserControl
{
    private LibraryViewModel? _library;

    private (SharedPair Pair, int Index)? _focused;

    public OverlapsPanel()
    {
        InitializeComponent();
        PairsList.AddHandler(KeyDownEvent, OnPairsKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_library is not null)
            {
                _library.PropertyChanging -= OnChanging;
                _library.PropertyChanged -= OnChanged;
                _library.Settled -= ShowChoice;
            }

            _library = DataContext as LibraryViewModel;
            if (_library is not null)
            {
                _library.PropertyChanging += OnChanging;
                _library.PropertyChanged += OnChanged;
                _library.Settled += ShowChoice;
            }

            ShowChoice();
        };
    }

    private void OnPairsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down) || e.Source is not Control { DataContext: SharedPair pair }
            || _library?.Overlapping?.Pairs is not { } pairs)
        {
            return;
        }

        var index = pairs.ToList().IndexOf(pair) + (e.Key == Key.Down ? 1 : -1);
        if (index >= 0 && index < pairs.Count)
        {
            FocusPair(index, NavigationMethod.Directional);
        }

        e.Handled = true;
    }

    private void OnChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Overlapping)
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { DataContext: SharedPair pair } focused
            && PairsList.IsVisualAncestorOf(focused))
        {
            _focused = (pair, PairsList.Items.IndexOf(pair));
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Overlapping))
        {
            ShowChoice();
        }

        if (e.PropertyName == nameof(LibraryViewModel.Overlapping) && _focused is { } was)
        {
            _focused = null;
            Dispatcher.UIThread.Post(() => Refocus(was.Pair, was.Index), DispatcherPriority.Loaded);
        }
    }

    private void Refocus(SharedPair was, int index)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (_library?.Overlapping?.Pairs is not { Count: > 0 } pairs || (focused is not null && PairsList.IsVisualAncestorOf(focused)))
        {
            return;
        }

        var same = pairs.Select((pair, at) => (pair, at)).FirstOrDefault(found => found.pair.Joins(was.Shown, was.Covered));
        var target = same.pair is not null ? same.at : Math.Clamp(index, 0, pairs.Count - 1);
        FocusPair(target, NavigationMethod.Tab);
    }

    private void ShowChoice()
    {
        var portraits = _library?.Overlapping?.Portraits;
        HudPortraits.IsChecked = portraits?.HudOnTop == true;
        SkinPortraits.IsChecked = portraits?.SkinsOnTop == true;
    }

    private void FocusPair(int index, NavigationMethod method)
    {
        PairsList.ScrollIntoView(index);
        PairsList.UpdateLayout();
        if (PairsList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyVisible) is { } button)
        {
            button.Focus(method);
            button.BringIntoView();
        }
    }
}
