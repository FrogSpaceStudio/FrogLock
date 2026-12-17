using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FrogLock.Desktop.Navigation;

public abstract record Route;

public sealed record LibraryRoute : Route;

public sealed record OrderRoute : Route;

public sealed record ExploreRoute : Route;

public sealed record ModDetailRoute(FrogLock.Core.Catalog.ProviderItemId Item) : Route;

public sealed record FilePickerRoute(FrogLock.Core.Catalog.ProviderItemId? Item, Guid? EntryId) : Route;

public sealed record UpdateReviewRoute(Guid EntryId) : Route;

public sealed record ProfilesRoute : Route;

public sealed record ProfileSwitchRoute : Route;

public sealed record ActivityRoute : Route;

public sealed record ToolsRoute : Route;

public sealed record SettingsRoute : Route;

public sealed record OnboardingRoute(OnboardingEntry Entry = OnboardingEntry.ChooseInstallation) : Route;

public enum OnboardingEntry
{
    ChooseInstallation,

    Resume,

    Repeat,
}

public sealed record PlanReviewRoute : Route;

public sealed record RecoveryRoute : Route;

public interface INavigator : INotifyPropertyChanged
{
    Route? CurrentRoute { get; }

    ScreenViewModel? Current { get; }

    void NavigateTo(Route route);

    bool GoBack();
}

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "El token de cargas no tiene temporizador: cancelarlo basta y no retiene recursos.")]
public abstract class ScreenViewModel : ObservableObject
{
    private CancellationTokenSource? _loads;

    public bool IsActive => _loads is not null;

    internal void Activate()
    {
        _loads = new CancellationTokenSource();
        OnActivated(_loads.Token);
    }

    internal void Deactivate()
    {
        if (_loads is null)
        {
            return;
        }

        _loads.Cancel();
        _loads = null;
        OnDeactivated();
    }

    protected virtual void OnActivated(CancellationToken loads)
    {
    }

    protected virtual void OnDeactivated()
    {
    }
}

public sealed partial class Navigator(Func<Route, ScreenViewModel> create) : ObservableObject, INavigator
{
    private readonly Dictionary<Route, ScreenViewModel> _screens = [];
    private readonly Stack<Route> _history = new();

    [ObservableProperty]
    public partial Route? CurrentRoute { get; private set; }

    [ObservableProperty]
    public partial ScreenViewModel? Current { get; private set; }

    public void NavigateTo(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route == CurrentRoute)
        {
            return;
        }

        if (CurrentRoute is { } previous)
        {
            _history.Push(previous);
        }

        Show(route);
    }

    public bool GoBack()
    {
        if (!_history.TryPop(out var route))
        {
            return false;
        }

        Show(route);
        return true;
    }

    private void Show(Route route)
    {
        Current?.Deactivate();
        if (!_screens.TryGetValue(route, out var screen))
        {
            screen = create(route);
            _screens.Add(route, screen);
        }

        CurrentRoute = route;
        Current = screen;
        screen.Activate();
    }
}
