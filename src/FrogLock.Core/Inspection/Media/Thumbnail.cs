namespace FrogLock.Core.Inspection.Media;

public sealed class Thumbnail
{
    public const int MaxSide = 1024;

    private readonly byte[] _pixels;

    private Thumbnail(int width, int height, byte[] pixels)
    {
        Width = width;
        Height = height;
        _pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlyMemory<byte> Pixels => _pixels;

    public static Thumbnail? FromPixels(int width, int height, byte[] pixels, out string problem)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        problem = width is < 1 or > MaxSide || height is < 1 or > MaxSide
            ? $"dimensiones {width}×{height} fuera de 1..{MaxSide}"
            : pixels.Length != (long)width * height * 4
                ? $"{pixels.Length} bytes para {width}×{height}, se esperaban {(long)width * height * 4}"
                : "";
        return problem.Length == 0 ? new Thumbnail(width, height, pixels) : null;
    }
}

public sealed record ThumbnailSpec(int MaxSide, bool Blur)
{
    public static ThumbnailSpec Card { get; } = new(512, Blur: false);

    public static ThumbnailSpec Hero { get; } = new(Thumbnail.MaxSide, Blur: false);

    public static ThumbnailSpec Icon { get; } = new(64, Blur: false);
}

public sealed record ThumbnailKey(Uri Source, ThumbnailSpec Spec, string Decoder);
