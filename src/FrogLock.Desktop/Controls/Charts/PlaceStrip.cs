using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public enum PlaceOwner
{
    Mine,
    Amber,
    Sapphire,
}

public sealed class PlaceStrip : Control
{
    private const double Gap = 3;

    private const double OthersShare = 0.45;

    public static readonly StyledProperty<IReadOnlyList<PlaceOwner>?> PlacesProperty = AvaloniaProperty.Register<PlaceStrip, IReadOnlyList<PlaceOwner>?>(nameof(Places));

    public static readonly StyledProperty<IBrush?> AmberBrushProperty = AvaloniaProperty.Register<PlaceStrip, IBrush?>(nameof(AmberBrush));

    public static readonly StyledProperty<IBrush?> SapphireBrushProperty = AvaloniaProperty.Register<PlaceStrip, IBrush?>(nameof(SapphireBrush));

    public static readonly StyledProperty<IBrush?> MineBrushProperty = AvaloniaProperty.Register<PlaceStrip, IBrush?>(nameof(MineBrush));

    static PlaceStrip() => AffectsRender<PlaceStrip>(PlacesProperty, AmberBrushProperty, SapphireBrushProperty, MineBrushProperty);

    public IReadOnlyList<PlaceOwner>? Places
    {
        get => GetValue(PlacesProperty);
        set => SetValue(PlacesProperty, value);
    }

    public IBrush? AmberBrush
    {
        get => GetValue(AmberBrushProperty);
        set => SetValue(AmberBrushProperty, value);
    }

    public IBrush? SapphireBrush
    {
        get => GetValue(SapphireBrushProperty);
        set => SetValue(SapphireBrushProperty, value);
    }

    public IBrush? MineBrush
    {
        get => GetValue(MineBrushProperty);
        set => SetValue(MineBrushProperty, value);
    }

    internal static Rect[] Blocks(IReadOnlyList<PlaceOwner> places, Size size)
    {
        var width = places.Count == 0 ? 0 : Math.Max(1, (size.Width - (Gap * (places.Count - 1))) / places.Count);
        return [.. places.Select((place, i) =>
        {
            var height = place == PlaceOwner.Mine ? size.Height : size.Height * OthersShare;
            return new Rect(i * (width + Gap), (size.Height - height) / 2, width, height);
        })];
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var places = Places ?? [];
        var blocks = Blocks(places, Bounds.Size);
        for (var i = 0; i < blocks.Length; i++)
        {
            var brush = places[i] switch { PlaceOwner.Mine => MineBrush, PlaceOwner.Amber => AmberBrush, _ => SapphireBrush };
            context.FillRectangle(brush ?? Brushes.Transparent, ChartGeometry.Snap(blocks[i], scale), 2);
        }
    }
}
