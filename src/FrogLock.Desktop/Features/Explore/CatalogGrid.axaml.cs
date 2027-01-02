using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Shell;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Features.Explore;

public sealed record CardRow(IReadOnlyList<CatalogCard> Cards);

public sealed partial class CatalogGrid : UserControl
{
    public const int MaxColumns = 6;

    public static readonly StyledProperty<ObservableCollection<CatalogCard>?> CardsProperty =
        AvaloniaProperty.Register<CatalogGrid, ObservableCollection<CatalogCard>?>(nameof(Cards));

    public static readonly StyledProperty<ICommand?> OpenCommandProperty = AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(OpenCommand));

    public static readonly StyledProperty<ICommand?> DownloadCommandProperty = AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(DownloadCommand));

    public static readonly StyledProperty<ICommand?> PlayCommandProperty = AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(PlayCommand));

    public static readonly StyledProperty<ICommand?> LoadMoreCommandProperty =
        AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(LoadMoreCommand));

    public static readonly StyledProperty<bool> ShowsImagesProperty = AvaloniaProperty.Register<CatalogGrid, bool>(nameof(ShowsImages), true);

    public static readonly StyledProperty<bool> IsSwitchingProperty = AvaloniaProperty.Register<CatalogGrid, bool>(nameof(IsSwitching));

    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<CatalogGrid, int>(nameof(Columns), 4);

    private const double NearEnd = 1.5;

    private const double AlmostGone = 0.6;

    private bool _arranging;

    private bool _leaving;

    private (CatalogCard Card, bool Plays)? _space;

    public CatalogGrid()
    {
        InitializeComponent();
        CardList.ItemsSource = Rows;
        CardList.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        CardList.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        CardList.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrolled);
        CardList.AddHandler(LostFocusEvent, OnLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        CardList.LayoutUpdated += (_, _) =>
        {
            if (KeyboardNavigation.GetTabOnceActiveElement(CardList) is Visual active
                && (TopLevel.GetTopLevel(active) is null || !active.IsEffectivelyVisible))
            {
                KeyboardNavigation.SetTabOnceActiveElement(CardList, null);
            }
        };
    }

    public event EventHandler? EmptiedWithFocus;

    public ObservableCollection<CatalogCard>? Cards
    {
        get => GetValue(CardsProperty);
        set => SetValue(CardsProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    public ICommand? DownloadCommand
    {
        get => GetValue(DownloadCommandProperty);
        set => SetValue(DownloadCommandProperty, value);
    }

    public ICommand? PlayCommand
    {
        get => GetValue(PlayCommandProperty);
        set => SetValue(PlayCommandProperty, value);
    }

    public ICommand? LoadMoreCommand
    {
        get => GetValue(LoadMoreCommandProperty);
        set => SetValue(LoadMoreCommandProperty, value);
    }

    public bool ShowsImages
    {
        get => GetValue(ShowsImagesProperty);
        set => SetValue(ShowsImagesProperty, value);
    }

    public bool IsSwitching
    {
        get => GetValue(IsSwitchingProperty);
        set => SetValue(IsSwitchingProperty, value);
    }

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        private set => SetValue(ColumnsProperty, value);
    }

    public ObservableCollection<CardRow> Rows { get; } = [];

    public double ScrollOffset
    {
        get => (CardList.Scroll as ScrollViewer)?.Offset.Y ?? 0;
        set
        {
            if (CardList.Scroll is ScrollViewer scroll)
            {
                scroll.Offset = scroll.Offset.WithY(value);
            }
        }
    }

    public void Restart()
    {
        if (_leaving)
        {
            return;
        }

        var fade = Motion.FadeTime(this);
        if (!IsSwitching || fade == default || Rows.Count == 0 || !IsEffectivelyVisible)
        {
            ScrollOffset = 0;
            return;
        }

        _leaving = true;
        CardList.Classes.Set("leaving", true);
        DispatcherTimer.RunOnce(Enter, fade * AlmostGone);
    }

    public bool FocusCard(int index)
    {
        Enter();
        Arrange();
        if (Cards is not { } cards || index < 0 || index >= cards.Count)
        {
            return false;
        }

        var card = cards[index];
        var row = index / Columns;
        CardList.ScrollIntoView(row);
        var button = CardList.ContainerFromIndex(row)?.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(candidate => candidate.DataContext == card && candidate.Classes.Contains("mod-card"));
        return button?.Focus(NavigationMethod.Directional) ?? false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CardsProperty)
        {
            if (change.OldValue is INotifyCollectionChanged before)
            {
                before.CollectionChanged -= OnCardsChanged;
            }

            if (change.NewValue is INotifyCollectionChanged after)
            {
                after.CollectionChanged += OnCardsChanged;
            }

            Arrange();
        }
        else if (change.Property == BoundsProperty)
        {
            FitColumns();
        }
        else if (change.Property == ColumnsProperty)
        {
            Arrange();
        }
    }

    private void OnScrolled(object? sender, ScrollChangedEventArgs e) => AskForMore();

    private void AskForMore()
    {
        if (CardList.Scroll is ScrollViewer { Viewport.Height: > 0 } scroll && IsEffectivelyVisible
            && scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - (scroll.Viewport.Height * NearEnd)
            && LoadMoreCommand is { } more && more.CanExecute(null))
        {
            more.Execute(null);
        }
    }

    private void Enter()
    {
        if (_leaving)
        {
            _leaving = false;
            Arrange();
            ScrollOffset = 0;
            CardList.Classes.Set("leaving", false);
        }
    }

    private void OnCardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_arranging)
        {
            _arranging = true;
            Dispatcher.UIThread.Post(Arrange, DispatcherPriority.Normal);
        }

        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            Dispatcher.UIThread.Post(AskForMore, DispatcherPriority.Background);
        }
    }

    private void Arrange()
    {
        _arranging = false;
        if (_leaving)
        {
            return;
        }

        var (focused, at) = Focused();
        var count = 0;
        foreach (var cards in (Cards ?? []).Chunk(Math.Max(Columns, 1)))
        {
            if (count >= Rows.Count)
            {
                Rows.Add(new CardRow(cards));
            }
            else if (!Rows[count].Cards.SequenceEqual(cards))
            {
                Rows[count] = new CardRow(cards);
            }

            count++;
        }

        while (Rows.Count > count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        if (focused is not null)
        {
            Dispatcher.UIThread.Post(() => KeepFocus(focused, at), DispatcherPriority.Loaded);
        }
    }

    private (CatalogCard? Card, int At) Focused() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Button { DataContext: CatalogCard card } button && CardList.IsVisualAncestorOf(button)
            ? (card, Rows.SelectMany(row => row.Cards).ToList().IndexOf(card))
            : (null, -1);

    private void KeepFocus(CatalogCard card, int at)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not null)
        {
            return;
        }

        if (Cards is { Count: > 0 } cards)
        {
            var now = cards.IndexOf(card);
            FocusCard(now >= 0 ? now : Math.Clamp(at, 0, cards.Count - 1));
        }
        else
        {
            EmptiedWithFocus?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static int ColumnsFor(Control view, double width)
    {
        var card = (double)view.FindResource("ExploreCardWidth")!;
        var gap = (double)view.FindResource("Space4")!;
        var room = view.FindResource("CardGridRoom") is Thickness margin ? margin.Left + margin.Right : 0;
        return Math.Clamp((int)((width - room + gap) / (card + gap)), 1, MaxColumns);
    }

    private void FitColumns()
    {
        if (Bounds.Width > 0)
        {
            Columns = ColumnsFor(this, Bounds.Width);
        }
    }

    private void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { DataContext: CatalogCard } button)
        {
            _space = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (!button.IsEffectivelyVisible && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
                {
                    FocusOrder.FocusNear(button);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private static CatalogCard? SwitchUnderSpace(KeyEventArgs e) =>
        e is { Key: Key.Space, Source: Button { DataContext: CatalogCard { ShowsSwitch: true } card } button } && button.Classes.Contains("mod-card")
            ? card
            : null;

    private static CatalogCard? SoundUnderSpace(KeyEventArgs e) =>
        e is { Key: Key.Space, KeyModifiers: KeyModifiers.None, Source: Button { DataContext: CatalogCard { ShowsPlay: true, ShowsSwitch: false } card } button }
        && button.Classes.Contains("mod-card")
            ? card
            : null;

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _space is { } pressed)
        {
            _space = null;
            e.Handled = true;
            if (SwitchUnderSpace(e) != pressed.Card)
            {
                return;
            }

            if (pressed.Plays)
            {
                Play(pressed.Card);
            }
            else if (pressed.Card.CanSwitch)
            {
                pressed.Card.IsOn = pressed.Card.IsOff;
            }
        }
        else if (SoundUnderSpace(e) is { } sound)
        {
            e.Handled = true;
            Play(sound);
        }
    }

    private void Play(CatalogCard sound)
    {
        if (PlayCommand is { } play && play.CanExecute(sound))
        {
            play.Execute(sound);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (SwitchUnderSpace(e) is { } card && (e.KeyModifiers == KeyModifiers.None || (e.KeyModifiers == KeyModifiers.Shift && card.ShowsPlay)))
        {
            if (_space?.Card != card)
            {
                _space = (card, e.KeyModifiers == KeyModifiers.Shift);
            }

            e.Handled = true;
            return;
        }

        if (SoundUnderSpace(e) is not null)
        {
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.PageUp or Key.PageDown
            && CardList.Scroll is ScrollViewer { } own && own.Extent.Height <= own.Viewport.Height && this.FindAncestorOfType<ScrollViewer>() is { } page)
        {
            if (e.Key == Key.PageUp)
            {
                page.PageUp();
            }
            else
            {
                page.PageDown();
            }

            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) || Cards is not { } cards
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault()?.DataContext is not CatalogCard from)
        {
            return;
        }

        FocusCard(cards.IndexOf(from) + e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -Columns,
            _ => Columns,
        });
        e.Handled = true;
    }
}
