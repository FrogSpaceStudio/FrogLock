using FrogLock.Contracts.Ipc.V1;
using SkiaSharp;

namespace FrogLock.PackageWorker.Media;

internal sealed record DecodedThumbnail(ThumbnailResult Result, byte[] Pixels);

internal static class ThumbnailDecoder
{
    private const int BlurSide = 12;

    private static readonly SKSamplingOptions _downscale = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public static DecodedThumbnail Decode(ThumbnailRequest request, byte[] encoded, MediaLimits limits)
    {
        if (encoded.Length > limits.MaxEncodedBytes)
        {
            return Rejected(request, ThumbnailProblem.EncodedTooLarge);
        }

        if (Sniff(encoded) is not { } format)
        {
            return Rejected(request, ThumbnailProblem.UnsupportedFormat);
        }

        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return Rejected(request, ThumbnailProblem.Corrupt);
        }

        var source = codec.Info;
        if (codec.EncodedFormat != format)
        {
            return Rejected(request, ThumbnailProblem.UnsupportedFormat, source);
        }

        if (source.Width <= 0 || source.Height <= 0 || source.Width > limits.MaxSourceSide || source.Height > limits.MaxSourceSide
            || (long)source.Width * source.Height > limits.MaxSourcePixels)
        {
            return Rejected(request, ThumbnailProblem.DimensionsTooLarge, source);
        }

        var frames = Math.Max(codec.FrameCount, 1);
        var maxSide = Math.Clamp(request.MaxSide, 1, limits.MaxOutputSide);
        var (width, height) = Fit(source.Width, source.Height, maxSide);

        var scaled = codec.GetScaledDimensions(Math.Min(1f, (float)Math.Max(width, height) / Math.Max(source.Width, source.Height)));
        if (scaled.Width < width || scaled.Height < height)
        {
            scaled = new SKSizeI(source.Width, source.Height);
        }

        using var decoded = new SKBitmap(Bgra(scaled.Width, scaled.Height));
        var outcome = codec.GetPixels(decoded.Info, decoded.GetPixels(), new SKCodecOptions(frameIndex: 0));
        if (outcome == SKCodecResult.InvalidScale)
        {
            return Rejected(request, ThumbnailProblem.Corrupt, source);
        }

        if (outcome != SKCodecResult.Success)
        {
            return Rejected(request, outcome == SKCodecResult.IncompleteInput ? ThumbnailProblem.Truncated : ThumbnailProblem.Corrupt, source);
        }

        using var output = Resize(decoded, width, height, request.Blur);
        var pixels = output.GetPixelSpan().ToArray();
        return new DecodedThumbnail(
            new ThumbnailResult
            {
                Id = request.Id,
                Outcome = ThumbnailOutcome.Completed,
                Width = width,
                Height = height,
                SourceWidth = source.Width,
                SourceHeight = source.Height,
                SourceFrames = frames,
            },
            pixels);
    }

    internal static SKEncodedImageFormat? Sniff(ReadOnlySpan<byte> encoded) => encoded switch
    {
        [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => SKEncodedImageFormat.Png,
        [0xFF, 0xD8, 0xFF, ..] => SKEncodedImageFormat.Jpeg,
        [(byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7' or (byte)'9', (byte)'a', ..] => SKEncodedImageFormat.Gif,
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => SKEncodedImageFormat.Webp,
        _ => null,
    };

    internal static (int Width, int Height) Fit(int width, int height, int maxSide)
    {
        if (width <= maxSide && height <= maxSide)
        {
            return (width, height);
        }

        var scale = (double)maxSide / Math.Max(width, height);
        return (Math.Clamp((int)Math.Round(width * scale), 1, maxSide), Math.Clamp((int)Math.Round(height * scale), 1, maxSide));
    }

    private static SKBitmap Resize(SKBitmap decoded, int width, int height, bool blur)
    {
        if (!blur)
        {
            return decoded.Width == width && decoded.Height == height
                ? decoded.Copy()
                : decoded.Resize(Bgra(width, height), _downscale) ?? throw new InvalidOperationException("Skia no redimensionó la imagen.");
        }

        var (tinyWidth, tinyHeight) = Fit(decoded.Width, decoded.Height, BlurSide);
        using var tiny = decoded.Resize(Bgra(tinyWidth, tinyHeight), _downscale) ?? throw new InvalidOperationException("Skia no redimensionó la imagen.");
        return tiny.Resize(Bgra(width, height), new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidOperationException("Skia no redimensionó la imagen.");
    }

    private static SKImageInfo Bgra(int width, int height) => new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());

    private static DecodedThumbnail Rejected(ThumbnailRequest request, ThumbnailProblem problem, SKImageInfo source = default) => new(
        new ThumbnailResult
        {
            Id = request.Id,
            Outcome = ThumbnailOutcome.Rejected,
            Problem = problem,
            Width = 0,
            Height = 0,
            SourceWidth = Math.Max(source.Width, 0),
            SourceHeight = Math.Max(source.Height, 0),
            SourceFrames = 0,
        },
        []);
}
