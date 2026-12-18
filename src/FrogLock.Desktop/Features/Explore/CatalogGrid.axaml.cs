using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Explore;

public sealed record CardRow(IReadOnlyList<CatalogCard> Cards);

public sealed partial class CatalogGrid : UserControl
{
    public const int MaxColumns = 6;

    public static readonly StyledProperty<ObservableCollection<CatalogCard>?> CardsProperty =
        AvaloniaProperty.Register<CatalogGrid, ObservableCollection<CatalogCard>?>(nameof(Cards));

    public static readonly StyledProperty<ICommand?> OpenCommandProperty = AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(OpenCommand));

    public static readonly StyledProperty<ICommand?> DownloadCommandProperty = AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(DownloadCommand));

    public static readonly StyledProperty<ICommand?> LoadMoreCommandProperty =
        AvaloniaProperty.Register<CatalogGrid, ICommand?>(nameof(LoadMoreCommand));

    public static readonly StyledProperty<bool> ShowsImagesProperty = AvaloniaProperty.Register<CatalogGrid, bool>(nameof(ShowsImages), true);

    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<CatalogGrid, int>(nameof(Columns), 4);

    private const double NearEnd = 1.5;

    private bool _arranging;

    public CatalogGrid()
    {
        InitializeComponent();
        CardList.ItemsSource = Rows;
        CardList.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        CardList.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrolled);
        CardList.LayoutUpdated += (_, _) =>
        {
            if (KeyboardNavigation.GetTabOnceActiveElement(CardList) is Visual active
                && (TopLevel.GetTopLevel(active) is null || !active.IsEffectivelyVisible))
            {
                KeyboardNavigation.SetTabOnceActiveElement(CardList, null);
            }
        };
    }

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

    public bool FocusCard(int index)
    {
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

    private void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (CardList.Scroll is ScrollViewer { Viewport.Height: > 0 } scroll && IsEffectivelyVisible
            && scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - (scroll.Viewport.Height * NearEnd)
            && LoadMoreCommand is { } more && more.CanExecute(null))
        {
            more.Execute(null);
        }
    }

    private void OnCardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_arranging)
        {
            _arranging = true;
            Dispatcher.UIThread.Post(Arrange, DispatcherPriority.Normal);
        }
    }

    private void Arrange()
    {
        _arranging = false;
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

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) || Cards is not { } cards
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault()?.DataContext is not CatalogCard card)
        {
            return;
        }

        FocusCard(cards.IndexOf(card) + e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -Columns,
            _ => Columns,
        });
        e.Handled = true;
    }
}
