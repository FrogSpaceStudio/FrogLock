using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Features.Home;

public sealed partial class HomeView : UserControl
{
    public const int Eight = 8;

    public static readonly StyledProperty<int> HeroColumnsProperty = AvaloniaProperty.Register<HomeView, int>(nameof(HeroColumns), 1);

    public static readonly StyledProperty<int> HeroRowsProperty = AvaloniaProperty.Register<HomeView, int>(nameof(HeroRows), 1);

    public static readonly StyledProperty<IReadOnlyList<int>> HeroHolesProperty = AvaloniaProperty.Register<HomeView, IReadOnlyList<int>>(nameof(HeroHoles), []);

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private long _told;

    private HomeViewModel? _home;
    private Window? _window;

    private bool _following;

    private int _tile = -1;

    private HeroTile? _hero;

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
        Page.SizeChanged += (_, e) =>
        {
            Page.Classes.Set("stacked", e.NewSize.Width < Measure("HomeHeaderRoom"));
            FitHeroes();
        };
        PageScroll.SizeChanged += (_, _) => FitHeroes();
        Banner.SizeChanged += (_, e) => FitBanner(e.NewSize.Width);
        TabArea.SizeChanged += (_, e) =>
            TabArea.Classes.Set("compact", (e.NewSize.Width - ((Eight - 1) * Measure("HomeTabGap"))) / Eight < Measure("HomeTabLabelMinWidth"));
        Tabs.AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Tunnel);
        HeroList.AddHandler(KeyDownEvent, OnHeroKey, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, e) => (_tile, _hero) = (TileOf(e.Source), (e.Source as Control)?.DataContext as HeroTile), RoutingStrategies.Bubble,
            handledEventsToo: true);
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

    public static FuncValueConverter<int, bool> IsSeveral { get; } = new(count => count > 1);

    public static FuncValueConverter<bool, string> PauseName { get; } = new(paused => paused ? Strings.Home_ResumeCarousel : Strings.Home_PauseCarousel);

    public int HeroColumns
    {
        get => GetValue(HeroColumnsProperty);
        private set => SetValue(HeroColumnsProperty, value);
    }

    public int HeroRows
    {
        get => GetValue(HeroRowsProperty);
        private set => SetValue(HeroRowsProperty, value);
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
            left.Heroes.PropertyChanged -= OnHeroPagesChanged;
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
        home.Heroes.PropertyChanged += OnHeroPagesChanged;
        home.Overlays.PropertyChanged += OnOverlaysChanged;
        home.Heroes.Fit(HeroColumns * HeroRows);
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
            case Key.Up when _tile >= HeroColumns:
                FocusTile(_tile - HeroColumns);
                break;
            case Key.Down when home.Heroes.Shown.Count - 1 is var last && _tile / HeroColumns < last / HeroColumns:
                FocusTile(Math.Min(_tile + HeroColumns, last));
                break;
            case Key.PageUp when home.Heroes.PreviousCommand.CanExecute(null):
                home.Heroes.PreviousCommand.Execute(null);
                break;
            case Key.PageDown when home.Heroes.NextCommand.CanExecute(null):
                home.Heroes.NextCommand.Execute(null);
                break;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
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

        var (at, hero) = (_tile, _hero);
        Dispatcher.UIThread.Post(() =>
        {
            if (_home?.Heroes.Shown is { Count: > 0 } shown && IsFocusLost())
            {
                FocusTile(hero is not null && shown.IndexOf(hero) is >= 0 and var same ? same : Math.Min(at, shown.Count - 1));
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
        Banner.Height = Math.Round(Math.Clamp(width * Measure("HomeBannerShare"), Measure("HomeBannerHeight"), Measure("HomeBannerMaxHeight")));
        Banner.Classes.Set("wide", width >= Measure("HomeBannerWideFrom"));
        var image = Math.Min(width, Math.Max(Math.Round(width * Measure("HomeBannerImageShare")), Measure("HomeBannerImageMinWidth")));
        var textEnd = Math.Min(BannerText.Margin.Left + BannerText.MaxWidth, width - BannerText.Margin.Right);
        BannerPicture.Width = image;
        BannerVeil.Width = Math.Max(image * Measure("HomeBannerVeilMinShare"), (textEnd - (width - image)) / Measure("HomeBannerVeilTextEnd"));
    }

    private void OnHeroPagesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HeroPages.Count))
        {
            FitHeroes();
        }
    }

    private void FitHeroes()
    {
        if (HeroArea.Bounds.Width is not (> 0 and var width))
        {
            return;
        }

        var gap = Measure("Space3");
        var columns = Math.Max(1, (int)((width + gap) / (Measure("HomeHeroMinWidth") + gap)));
        var tile = (width - ((columns - 1) * gap)) / columns / Measure("HomeHeroRatio");
        var unfolded = WaitingScroll.IsVisible ? WaitingScroll.Bounds.Height + WaitingScroll.Margin.Top + WaitingScroll.Margin.Bottom : 0;
        var room = PageScroll.Bounds.Height + unfolded - (HeroesCard.Bounds.Bottom - HeroArea.Bounds.Height);
        var rows = Math.Max(1, (int)((room + gap) / (tile + gap)));
        if (_home?.Heroes.Count is > 0 and var count)
        {
            rows = Math.Min(rows, (count + columns - 1) / columns);
        }

        HeroArea.Height = (rows * (tile + gap)) - gap;
        (HeroColumns, HeroRows) = (columns, rows);
        if (HeroHoles.Count != columns * rows)
        {
            HeroHoles = [.. Enumerable.Range(0, columns * rows)];
        }

        _home?.Heroes.Fit(columns * rows);
    }

    private void FitWaiting(double height) =>
        WaitingScroll.MaxHeight = Math.Max(Measure("HomeWaitingMinHeight"), height - Measure("HomeStatusHeight") - Measure("HomePageRoom"));

    private void FitStatus() =>
        StatusCard.Classes.Set("tight", StatusText.Bounds.Width < StatusDetail.TextLayout.TextLines.Sum(line => line.WidthIncludingTrailingWhitespace) + Measure("HomeStatusProfileRoom"));

    private double Measure(string token) => (double)this.FindResource(token)!;
}
