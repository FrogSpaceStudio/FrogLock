using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Controls;

public sealed class ThumbnailSource(RequestThumbnail request, Uri image, ThumbnailSpec spec)
{
    public RequestThumbnail Request { get; } = request;

    public Uri Image { get; } = image;

    public ThumbnailSpec Spec { get; } = spec;

    public bool OnDiskOnly { get; init; }
}

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "El token de la lectura no tiene temporizador y se libera al salir del árbol visual o al cambiar de imagen.")]
public sealed class ImageSlot : Decorator
{
    public static readonly StyledProperty<ThumbnailSource?> SourceProperty =
        AvaloniaProperty.Register<ImageSlot, ThumbnailSource?>(nameof(Source));

    public static readonly DirectProperty<ImageSlot, bool> HasImageProperty =
        AvaloniaProperty.RegisterDirect<ImageSlot, bool>(nameof(HasImage), slot => slot.HasImage);

    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<ImageSlot, double>(nameof(Ratio), double.NaN);

    public static readonly StyledProperty<bool> KeepsShapeProperty =
        AvaloniaProperty.Register<ImageSlot, bool>(nameof(KeepsShape));

    public static readonly StyledProperty<bool> ShowsWholeProperty =
        AvaloniaProperty.Register<ImageSlot, bool>(nameof(ShowsWhole));

    private static long _places;

    private static readonly TimeSpan _late = TimeSpan.FromMilliseconds(100);

    private CancellationTokenSource? _loading;
    private WriteableBitmap? _bitmap;
    private bool _hasImage;
    private bool _attached;

    static ImageSlot()
    {
        ClipToBoundsProperty.OverrideDefaultValue<ImageSlot>(true);
        AffectsMeasure<ImageSlot>(RatioProperty, KeepsShapeProperty);
        AffectsRender<ImageSlot>(ShowsWholeProperty);
    }

    public ImageSlot() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    public ThumbnailSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool HasImage
    {
        get => _hasImage;
        private set => SetAndRaise(HasImageProperty, ref _hasImage, value);
    }

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public bool KeepsShape
    {
        get => GetValue(KeepsShapeProperty);
        set => SetValue(KeepsShapeProperty, value);
    }

    public bool ShowsWhole
    {
        get => GetValue(ShowsWholeProperty);
        set => SetValue(ShowsWholeProperty, value);
    }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override Size MeasureOverride(Size availableSize)
    {
        var measured = base.MeasureOverride(availableSize);
        if (KeepsShape)
        {
            return _bitmap is { } shown ? Shape(shown.Size, availableSize) : measured;
        }

        return double.IsNaN(Ratio) || Ratio <= 0 || double.IsInfinity(availableSize.Width)
            ? measured
            : new Size(availableSize.Width, availableSize.Width / Ratio);
    }

    internal static WriteableBitmap ToBitmap(Thumbnail thumbnail)
    {
        var bitmap = new WriteableBitmap(new PixelSize(thumbnail.Width, thumbnail.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        var rowBytes = thumbnail.Width * 4;
        if (!MemoryMarshal.TryGetArray(thumbnail.Pixels, out var pixels))
        {
            pixels = new ArraySegment<byte>(thumbnail.Pixels.ToArray());
        }

        for (var y = 0; y < thumbnail.Height; y++)
        {
            Marshal.Copy(pixels.Array!, pixels.Offset + (y * rowBytes), buffer.Address + (y * buffer.RowBytes), rowBytes);
        }

        return bitmap;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        base.Render(context);
        if (_bitmap is not { } bitmap || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var size = bitmap.Size;
        if (KeepsShape)
        {
            context.DrawImage(bitmap, new Rect(size), new Rect(Bounds.Size));
            return;
        }

        if (ShowsWhole)
        {
            var whole = size * Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
            context.DrawImage(bitmap, new Rect(size), new Rect(Bounds.Size).CenterRect(new Rect(whole)));
            return;
        }

        var scale = Math.Max(Bounds.Width / size.Width, Bounds.Height / size.Height);
        var visible = new Size(Bounds.Width / scale, Bounds.Height / scale);
        var source = new Rect(new Point((size.Width - visible.Width) / 2, (size.Height - visible.Height) / 2), visible);
        context.DrawImage(bitmap, source, new Rect(Bounds.Size));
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
        Show(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            Show(null);
            if (_attached)
            {
                Load();
            }
        }
    }

    private void Load()
    {
        if (Source is not { } source)
        {
            return;
        }

        _loading = new CancellationTokenSource();
        Loading = LoadAsync(source, _places++, _loading.Token);
    }

    private async Task LoadAsync(ThumbnailSource source, long place, CancellationToken cancellationToken)
    {
        Thumbnail? thumbnail;
        var asked = Stopwatch.GetTimestamp();
        try
        {
            thumbnail = await Task.Run(() => source.OnDiskOnly
                ? source.Request.FindAsync(source.Image, source.Spec, cancellationToken)
                : source.Request.ExecuteAsync(source.Image, source.Spec, cancellationToken, place), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (thumbnail is not null && !cancellationToken.IsCancellationRequested && ReferenceEquals(Source, source))
        {
            Show(ToBitmap(thumbnail));
            if (Stopwatch.GetElapsedTime(asked) > _late)
            {
                Motion.FadeIn(this);
            }
        }
    }

    private Size Shape(Size image, Size available)
    {
        var width = Math.Min(image.Width, double.IsInfinity(available.Width) ? image.Width : available.Width);
        var height = width * image.Height / image.Width;
        var tallest = Math.Min(MaxHeight, available.Height);
        if (!double.IsInfinity(tallest) && height > tallest)
        {
            height = tallest;
            width = height * image.Width / image.Height;
        }

        return new Size(width, height);
    }

    private void Show(WriteableBitmap? bitmap)
    {
        if (bitmap is null)
        {
            _loading?.Cancel();
            _loading?.Dispose();
            _loading = null;
        }

        _bitmap?.Dispose();
        _bitmap = bitmap;
        HasImage = bitmap is not null;
        if (Child is { } placeholder)
        {
            placeholder.IsVisible = bitmap is null;
        }

        InvalidateVisual();
        if (KeepsShape)
        {
            InvalidateMeasure();
        }
    }
}
