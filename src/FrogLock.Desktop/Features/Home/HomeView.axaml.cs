using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Core.Catalog;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Features.Home;

public sealed partial class HomeView : UserControl
{
    public const int Eight = 8;

    private const int MostHeroes = 12;

    private const double VeilOpens = 0.42;

    public static readonly StyledProperty<int> HeroesPerPageProperty = AvaloniaProperty.Register<HomeView, int>(nameof(HeroesPerPage), 1);

    public static readonly StyledProperty<IReadOnlyList<int>> HeroHolesProperty = AvaloniaProperty.Register<HomeView, IReadOnlyList<int>>(nameof(HeroHoles), []);

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private long _told;

    private HomeViewModel? _home;
    private Window? _window;

    private bool _following;

    private int _tile = -1;

    public HomeView()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => Tell();
        TrendsCard.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty)
            {
                Hold();
            }
        };
        SizeChanged += (_, e) => FitWaiting(e.NewSize.Height);
        StatusCard.SizeChanged += (_, e) => StatusCard.Classes.Set("tall", e.NewSize.Width < Measure("HomeStatusTallBelow"));
        StatusText.SizeChanged += (_, _) => FitStatus();
        StatusDetail.SizeChanged += (_, _) => FitStatus();
        Page.SizeChanged += (_, e) => Page.Classes.Set("stacked", e.NewSize.Width < Measure("HomeHeaderRoom"));
        Banner.SizeChanged += (_, e) => FitBanner(e.NewSize.Width);
        TabArea.SizeChanged += (_, e) =>
            TabArea.Classes.Set("compact", (e.NewSize.Width - ((Eight - 1) * Measure("HomeTabGap"))) / Eight < Measure("HomeTabLabelMinWidth"));
        HeroArea.SizeChanged += (_, e) => FitHeroes(e.NewSize.Width);
        Tabs.AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Tunnel);
        HeroList.AddHandler(KeyDownEvent, OnHeroKey, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, e) => _tile = TileOf(e.Source), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(LostFocusEvent, (_, e) => FindFocus(e.Source as InputElement), RoutingStrategies.Bubble, handledEventsToo: true);
        HeroList.LayoutUpdated += (_, _) =>
        {
            if (KeyboardNavigation.GetTabOnceActiveElement(HeroList) is Visual last && (TopLevel.GetTopLevel(last) is null || !last.IsEffectivelyVisible))
            {
                KeyboardNavigation.SetTabOnceActiveElement(HeroList, null);
            }
        };
    }

    public static IReadOnlyList<int> EightHoles { get; } = [.. Enumerable.Range(0, Eight)];

    public static FuncValueConverter<CatalogTag?, Geometry?> KindIcon { get; } = new(tag =>
        Application.Current?.TryGetResource(tag?.Kind switch
        {
            CatalogKind.Skin => "IconKindSkin",
            CatalogKind.Hud => "IconKindHud",
            CatalogKind.Model => "IconKindModel",
            CatalogKind.Animation => "IconKindAnimation",
            CatalogKind.Gameplay => "IconKindGameplay",
            CatalogKind.Map => "IconKindMap",
            CatalogKind.Fixes => "IconKindFixes",
            _ => "IconTag",
        }, null, out var icon) == true ? icon as Geometry : null);

    public static FuncValueConverter<int, bool> IsSeveral { get; } = new(count => count > 1);

    public static FuncValueConverter<bool, string> PauseName { get; } = new(paused => paused ? Strings.Home_ResumeCarousel : Strings.Home_PauseCarousel);

    public int HeroesPerPage
    {
        get => GetValue(HeroesPerPageProperty);
        private set => SetValue(HeroesPerPageProperty, value);
    }

    public IReadOnlyList<int> HeroHoles
    {
        get => GetValue(HeroHolesProperty);
        private set => SetValue(HeroHolesProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as HomeViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
        {
            Follow(DataContext as HomeViewModel);
        }
    }

    private void Follow(HomeViewModel? home)
    {
        if (home == _home)
        {
            return;
        }

        if (_home is { } left)
        {
            _clock.Stop();
            left.PropertyChanged -= OnHomeChanged;
            left.Carousel.PropertyChanged -= OnCarouselChanged;
            left.Heroes.Shown.CollectionChanged -= OnHeroesChanged;
            left.Overlays.PropertyChanged -= OnOverlaysChanged;
            if (_window is not null)
            {
                _window.PropertyChanged -= OnWindowChanged;
                _window.Classes.CollectionChanged -= OnWindowClassesChanged;
            }

            _window = null;
            left.Carousel.Hold(CarouselHold.Pointer | CarouselHold.Keyboard | CarouselHold.Window | CarouselHold.Covered, false);
        }

        _home = home;
        if (home is null)
        {
            return;
        }

        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.PropertyChanged += OnWindowChanged;
            _window.Classes.CollectionChanged += OnWindowClassesChanged;
        }

        home.PropertyChanged += OnHomeChanged;
        home.Carousel.PropertyChanged += OnCarouselChanged;
        home.Heroes.Shown.CollectionChanged += OnHeroesChanged;
        home.Overlays.PropertyChanged += OnOverlaysChanged;
        home.Heroes.Fit(HeroesPerPage);
        ShowTabs(home);
        Hold();
        RunClock();
    }

    private void OnHomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.Trends) && _home is { } home)
        {
            ShowTabs(home);
        }
        else if (e.PropertyName == nameof(HomeViewModel.Current))
        {
            Motion.FadeIn(BannerBody);
        }
    }

    private void OnCarouselChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Carousel.Index) or nameof(Carousel.Count))
        {
            ShowChosen();
        }
        else if (e.PropertyName == nameof(Carousel.Moves))
        {
            RunClock();
        }
    }

    private void OnOverlaysChanged(object? sender, PropertyChangedEventArgs e) => Hold();

    private void OnWindowClassesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Hold();

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowBase.IsActiveProperty)
        {
            Hold();
        }
    }

    private void Hold()
    {
        if (_home is not { Carousel: var carousel } home)
        {
            return;
        }

        carousel.Hold(CarouselHold.Pointer, TrendsCard.IsPointerOver);
        carousel.Hold(CarouselHold.Keyboard, TrendsCard.IsKeyboardFocusWithin && _window?.Classes.Contains(FocusRing.Keyboard) == true);
        carousel.Hold(CarouselHold.Window, _window is { IsActive: false });
        carousel.Hold(CarouselHold.Covered, home.Overlays.Current is not null);
    }

    private void RunClock()
    {
        if (_home?.Carousel.Moves != true)
        {
            _clock.Stop();
        }
        else if (!_clock.IsEnabled)
        {
            _told = Stopwatch.GetTimestamp();
            _clock.Start();
        }
    }

    private void Tell()
    {
        var now = Stopwatch.GetTimestamp();
        var passed = Stopwatch.GetElapsedTime(_told, now);
        _told = now;
        _home?.Carousel.Advance(passed);
    }

    private void OnPause(object? sender, RoutedEventArgs e) => _home?.Carousel.TogglePause();

    private void ShowTabs(HomeViewModel home)
    {
        var focused = Tabs.IsKeyboardFocusWithin;
        _following = true;
        Tabs.ItemsSource = home.Trends;
        _following = false;
        Tabs.Classes.Set("single", home.Trends.Count == 1);
        ShowChosen();
        if (focused)
        {
            Dispatcher.UIThread.Post(() => FocusTab(Tabs.SelectedIndex), DispatcherPriority.Loaded);
        }
    }

    private void ShowChosen()
    {
        if (_home is { } home && home.Carousel.Index < home.Trends.Count)
        {
            _following = true;
            Tabs.SelectedIndex = home.Carousel.Index;
            _following = false;
        }
    }

    private void OnTabChosen(object? sender, SelectionChangedEventArgs e) => Pick();

    private void OnTabTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            Pick();
        }
    }

    private void Pick()
    {
        if (!_following && _home is { } home && Tabs.SelectedIndex is >= 0 and var at && at < home.Carousel.Count)
        {
            home.Carousel.Pick(at);
        }
    }

    private void OnTabKey(object? sender, KeyEventArgs e)
    {
        var last = Tabs.ItemCount - 1;
        int? to = e.KeyModifiers != KeyModifiers.None ? null : e.Key switch
        {
            Key.Left => Tabs.SelectedIndex - 1,
            Key.Right => Tabs.SelectedIndex + 1,
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (to is { } at)
        {
            Tabs.SelectedIndex = Math.Clamp(at, 0, last);
            FocusTab(Tabs.SelectedIndex);
            e.Handled = true;
        }
    }

    private void FocusTab(int at) => Tabs.ContainerFromIndex(at)?.Focus(NavigationMethod.Directional);

    private void OnHeroKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _home is not { } home || _tile < 0)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
                FocusTile(_tile - 1);
                break;
            case Key.Right:
                FocusTile(_tile + 1);
                break;
            case Key.PageUp when home.Heroes.PreviousCommand.CanExecute(null):
                home.Heroes.PreviousCommand.Execute(null);
                break;
            case Key.PageDown when home.Heroes.NextCommand.CanExecute(null):
                home.Heroes.NextCommand.Execute(null);
                break;
            case Key.PageUp or Key.PageDown:
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private int TileOf(object? source) =>
        _home is { } home && source is Button { DataContext: HeroTile hero } button && HeroList.IsVisualAncestorOf(button) ? home.Heroes.Shown.IndexOf(hero) : -1;

    private void FocusTile(int at) =>
        HeroList.ContainerFromIndex(at)?.GetVisualDescendants().OfType<Button>().FirstOrDefault()?.Focus(NavigationMethod.Directional);

    private void OnHeroesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_tile < 0)
        {
            return;
        }

        var at = _tile;
        Dispatcher.UIThread.Post(() =>
        {
            if (_home is { Heroes.Shown.Count: > 0 and var count } && IsFocusLost())
            {
                FocusTile(Math.Min(at, count - 1));
            }
        }, DispatcherPriority.Loaded);
    }

    private void FindFocus(InputElement? lost)
    {
        if (lost is not null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!lost.IsEffectivelyVisible && IsFocusLost())
                {
                    FocusOrder.FocusNear(lost);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void OnPageButton(object? sender, RoutedEventArgs e)
    {
        var (pressed, other) = sender == NextHeroes ? (NextHeroes, PreviousHeroes) : (PreviousHeroes, NextHeroes);
        Dispatcher.UIThread.Post(() =>
        {
            if (!pressed.IsEffectivelyEnabled && (pressed.IsFocused || IsFocusLost()))
            {
                other.Focus(NavigationMethod.Directional);
            }
        }, DispatcherPriority.Loaded);
    }

    private bool IsFocusLost() => TopLevel.GetTopLevel(this)?.FocusManager is { } focus && focus.GetFocusedElement() is null;

    private void FitBanner(double width)
    {
        var image = Math.Min(width, Math.Clamp(width / 2, Measure("HomeBannerImageMinWidth"), Measure("HomeBannerImageMaxWidth")));
        (BannerImage.Width, BannerImage.Height) = (image, image / Measure("CardMediaRatio"));
        BannerVeil.Width = Math.Min(width, image / (1 - VeilOpens));
    }

    private void FitHeroes(double width)
    {
        var gap = Measure("Space3");
        var fit = Math.Clamp((int)((width + gap) / (Measure("HomeHeroMinWidth") + gap)), 1, MostHeroes);
        HeroArea.Height = (width - ((fit - 1) * gap)) / fit / Measure("HomeHeroRatio");
        if (fit != HeroesPerPage || HeroHoles.Count == 0)
        {
            HeroesPerPage = fit;
            HeroHoles = [.. Enumerable.Range(0, fit)];
        }

        _home?.Heroes.Fit(fit);
    }

    private void FitWaiting(double height) =>
        WaitingScroll.MaxHeight = Math.Max(Measure("HomeWaitingMinHeight"), height - Measure("HomeStatusHeight") - Measure("HomePageRoom"));

    private void FitStatus() =>
        StatusCard.Classes.Set("tight", StatusText.Bounds.Width < StatusDetail.TextLayout.TextLines.Sum(line => line.WidthIncludingTrailingWhitespace) + Measure("HomeStatusProfileRoom"));

    private double Measure(string token) => (double)this.FindResource(token)!;
}
