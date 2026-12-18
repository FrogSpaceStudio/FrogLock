using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Controls;

public sealed class CoverSource(Func<CancellationToken, Task<IReadOnlyList<ThumbnailSource>?>> load)
{
    private IReadOnlyList<ThumbnailSource>? _tiles;

    public async Task<IReadOnlyList<ThumbnailSource>> TilesAsync(CancellationToken cancellationToken)
    {
        _tiles ??= await load(cancellationToken);
        return _tiles ?? [];
    }
}

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "El token de la lectura se libera al salir del árbol visual o al cambiar de origen.")]
public sealed class CoverMosaic : Panel
{
    public static readonly StyledProperty<CoverSource?> SourceProperty = AvaloniaProperty.Register<CoverMosaic, CoverSource?>(nameof(Source));

    public static readonly StyledProperty<double> RatioProperty = AvaloniaProperty.Register<CoverMosaic, double>(nameof(Ratio), 1);

    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<CoverMosaic, double>(nameof(Gap));

    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(150);

    private CancellationTokenSource? _loading;
    private bool _attached;

    static CoverMosaic() => AffectsMeasure<CoverMosaic>(RatioProperty, GapProperty);

    public CoverSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsInfinity(availableSize.Width))
        {
            return default;
        }

        var size = new Size(availableSize.Width, availableSize.Width / Ratio);
        for (var at = 0; at < Children.Count; at++)
        {
            Children[at].Measure(Tile(at, size).Size);
        }

        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var at = 0; at < Children.Count; at++)
        {
            Children[at].Arrange(Tile(at, finalSize));
        }

        return finalSize;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        Clear();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            Clear();
            if (_attached)
            {
                Load();
            }
        }
    }

    private Rect Tile(int at, Size size)
    {
        if (Children.Count == 1)
        {
            return new Rect(size);
        }

        var wide = Math.Max((size.Width - Gap) * 2 / 3, 0);
        if (at == 0)
        {
            return new Rect(0, 0, wide, size.Height);
        }

        var narrow = Math.Max(size.Width - Gap - wide, 0);
        var tall = Children.Count == 2 ? size.Height : Math.Max((size.Height - Gap) / 2, 0);
        return new Rect(wide + Gap, (at - 1) * (tall + Gap), narrow, tall);
    }

    private void Load()
    {
        if (Source is { } source)
        {
            _loading = new CancellationTokenSource();
            Loading = LoadAsync(source, _loading.Token);
        }
    }

    private async Task LoadAsync(CoverSource source, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_settle, cancellationToken);
            foreach (var tile in await source.TilesAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Children.Add(new ImageSlot { Source = tile });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Clear()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        Children.Clear();
    }
}
