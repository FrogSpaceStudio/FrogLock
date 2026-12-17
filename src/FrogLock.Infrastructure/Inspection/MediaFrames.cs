using System.Buffers.Binary;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.Core.Inspection.Media;

namespace FrogLock.Infrastructure.Inspection;

internal sealed record MediaAnswer(Thumbnail? Image, ThumbnailProblem? Problem);

internal static class MediaFrames
{
    private const int HeaderBytes = sizeof(int);

    public static void WriteRequest(Stream input, ThumbnailRequest request, ReadOnlySpan<byte> encoded)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(request, IpcJsonContext.Default.ThumbnailRequest);
        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        input.Write(header);
        input.Write(body);
        BinaryPrimitives.WriteInt32LittleEndian(header, encoded.Length);
        input.Write(header);
        input.Write(encoded);
        input.Flush();
    }

    public static MediaAnswer ReadAnswer(Stream output, ThumbnailRequest request)
    {
        var headerLength = ReadLength(output);
        if (headerLength is < 1 or > IpcProtocol.MaxMediaHeaderBytes)
        {
            throw new InvalidDataException($"cabecera de {headerLength} bytes");
        }

        var body = new byte[headerLength];
        output.ReadExactly(body);
        ThumbnailResult? result;
        try
        {
            result = JsonSerializer.Deserialize(body, IpcJsonContext.Default.ThumbnailResult);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("la cabecera no cumple el esquema");
        }

        if (result is null || result.Id != request.Id || !Enum.IsDefined(result.Outcome) || (result.Problem is { } problem && !Enum.IsDefined(problem)))
        {
            throw new InvalidDataException("la cabecera no responde a la petición");
        }

        var expected = result.Outcome switch
        {
            ThumbnailOutcome.Completed when result.Problem is null && result.Width is >= 1 && result.Height is >= 1
                && result.Width <= request.MaxSide && result.Height <= request.MaxSide => (long)result.Width * result.Height * 4,
            ThumbnailOutcome.Rejected when result.Problem is not null && result.Width == 0 && result.Height == 0 => 0L,
            _ => throw new InvalidDataException($"{result.Outcome} con {result.Width}×{result.Height} y motivo {result.Problem?.ToString() ?? "ninguno"}"),
        };

        var payloadLength = ReadLength(output);
        if (payloadLength != expected)
        {
            throw new InvalidDataException($"{payloadLength} bytes de píxeles para {result.Width}×{result.Height}");
        }

        var pixels = new byte[payloadLength];
        output.ReadExactly(pixels);
        if (result.Outcome == ThumbnailOutcome.Rejected)
        {
            return new MediaAnswer(null, result.Problem);
        }

        return new MediaAnswer(Thumbnail.FromPixels(result.Width, result.Height, pixels, out var invalid)
            ?? throw new InvalidDataException(invalid), null);
    }

    private static int ReadLength(Stream output)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        output.ReadExactly(header);
        return BinaryPrimitives.ReadInt32LittleEndian(header);
    }
}
