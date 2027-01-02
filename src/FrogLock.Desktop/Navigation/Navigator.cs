using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FrogLock.Desktop.Navigation;

public abstract record Route
{
    internal virtual Route Destination => this;
}

public sealed record LibraryRoute : Route;

public sealed record HomeRoute : Route;

public sealed record ExploreRoute : Route;

public sealed record ModDetailRoute(FrogLock.Core.Catalog.ProviderItemId Item) : Route
{
    internal override Route Destination => new ExploreRoute();
}

public sealed record CollectionRoute(FrogLock.Core.Catalog.ProviderItemId Item) : Route
{
    internal override Route Destination => new ExploreRoute();
}

public sealed record UpdateReviewRoute(Guid EntryId) : Route;

public sealed record ProfilesRoute : Route;

public sealed record ProfileSwitchRoute : Route;

public sealed record ActivityRoute : Route;

public sealed record ToolsRoute : Route;

public sealed record SettingsRoute : Route;

public sealed record StatsRoute : Route;

public sealed record StatsMatchRoute(long MatchId, uint Account, uint? Self) : Route
{
    internal override Route Destination => new StatsRoute();
}

public sealed record ConfigRoute : Route;

public sealed record OnboardingRoute : Route;

public sealed record WritePermissionRoute(TaskCompletionSource<bool>? Answer = null) : Route;

public sealed record ImportModsRoute(bool IsFirstTime = false) : Route;

public sealed record PlanReviewRoute : Route;

public sealed record RecoveryRoute : Route;

public interface INavigator : INotifyPropertyChanged
{
    Route? CurrentRoute { get; }

    ScreenViewModel? Current { get; }

    void NavigateTo(Route route, object? place = null);

    bool GoBack();

    bool GoForward();

    void Leave();

    bool GoBackTo(Route route, object? place);

    void ResumeAt(Route destination);

    void ReturnToStart();

    event Action? ReturnedToStart;

    void Suspend();

    void Reactivate();
}

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "El token de cargas no tiene temporizador: cancelarlo basta y no retiene recursos.")]
public abstract class ScreenViewModel : ObservableObject
{
    private CancellationTokenSource? _loads;

    public bool IsActive => _loads is not null;

    public virtual bool FillsWindow => false;

    public virtual bool SitsOnVeil => false;

    internal virtual object? Whereabouts => null;

    internal virtual void ReturnToPlace(object? place)
    {
    }

    internal virtual void ReturnToStart()
    {
    }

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

    internal void Suspend()
    {
        Deactivate();
        OnSuspended();
    }

    protected virtual void OnSuspended()
    {
    }
}

public sealed partial class Navigator(Func<Route, ScreenViewModel> create) : ObservableObject, INavigator
{
    private readonly Dictionary<Route, ScreenViewModel> _screens = [];
    private readonly Stack<Visit> _back = new();
    private readonly Stack<Visit> _forward = new();

    private readonly Dictionary<Route, Visit> _last = [];
    private Visit? _visit;

    [ObservableProperty]
    public partial Route? CurrentRoute { get; private set; }

    [ObservableProperty]
    public partial ScreenViewModel? Current { get; private set; }

    public event Action? ReturnedToStart;

    public void NavigateTo(Route route, object? place = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route == CurrentRoute && (place is null || Equals(place, Current!.Whereabouts)))
        {
            return;
        }

        Advance(new Visit(route, _visit) { Place = place }, restore: place is not null);
    }

    public bool GoBack() => Travel(_back, _forward);

    public bool GoForward() => Travel(_forward, _back);

    public bool GoBackTo(Route route, object? place) =>
        _back.TryPeek(out var previous) && previous.Route == route && Equals(previous.Place, place) && GoBack();

    public void Leave()
    {
        if (_visit is not { } visit)
        {
            return;
        }

        if (visit.From is { } from && _back.TryPeek(out var previous) && previous == from)
        {
            GoBack();
        }
        else if (visit.From is { } origin)
        {
            Advance(origin.Again(), restore: true);
        }
        else
        {
            NavigateTo(visit.Route.Destination);
        }
    }

    public void ResumeAt(Route destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (destination == CurrentRoute?.Destination)
        {
            return;
        }

        if (_last.GetValueOrDefault(destination) is { } last)
        {
            Advance(last.Again(), restore: false);
        }
        else
        {
            NavigateTo(destination);
        }
    }

    public void ReturnToStart()
    {
        if (_visit is not { } visit)
        {
            return;
        }

        var start = visit.Route.Destination;
        if (visit.Route != start)
        {
            Advance(new Visit(start, null), restore: false);
            Current!.ReturnToStart();
        }
        else
        {
            var place = Current!.Whereabouts;
            Current.ReturnToStart();
            if (!Equals(place, Current.Whereabouts))
            {
                visit.Place = place;
                _back.Push(visit);
                _forward.Clear();
                Arrive(new Visit(start, null));
            }
        }

        ReturnedToStart?.Invoke();
    }

    public void Suspend()
    {
        foreach (var screen in _screens.Values)
        {
            screen.Suspend();
        }
    }

    public void Reactivate()
    {
        if (Current is { IsActive: false } screen)
        {
            screen.Activate();
        }
    }

    private void Advance(Visit next, bool restore)
    {
        if (_visit is { } leaving)
        {
            leaving.Place = Current!.Whereabouts;
            _back.Push(leaving);
        }

        _forward.Clear();
        Show(next, restore);
    }

    private bool Travel(Stack<Visit> from, Stack<Visit> to)
    {
        while (from.TryPop(out var next))
        {
            if (next.Route == CurrentRoute && Equals(next.Place, Current!.Whereabouts))
            {
                continue;
            }

            if (_visit is { } leaving)
            {
                leaving.Place = Current!.Whereabouts;
                to.Push(leaving);
            }

            Show(next, restore: true);
            return true;
        }

        return false;
    }

    private void Show(Visit next, bool restore)
    {
        if (next.Route != CurrentRoute)
        {
            Current?.Deactivate();
            if (!_screens.TryGetValue(next.Route, out var screen))
            {
                screen = create(next.Route);
                _screens.Add(next.Route, screen);
            }

            Arrive(next);
            CurrentRoute = next.Route;
            Current = screen;
            screen.Activate();
        }
        else
        {
            Arrive(next);
        }

        if (restore)
        {
            Current!.ReturnToPlace(next.Place);
        }
    }

    private void Arrive(Visit visit)
    {
        _visit = visit;
        _last[visit.Route.Destination] = visit;
    }

    private sealed class Visit(Route route, Visit? from)
    {
        public Route Route { get; } = route;

        public Visit? From { get; } = from;

        public object? Place { get; set; }

        public Visit Again() => new(Route, From) { Place = Place };
    }
}
