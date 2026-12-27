using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;

namespace FrogLock.PackageWorker.Protocol;

internal static class Frames
{
    private const int HeaderBytes = sizeof(int);

    public static bool TryReadRequest(Stream input, [NotNullWhen(true)] out WorkerRequest? request, out string error)
    {
        request = null;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (!TryReadExactly(input, header))
        {
            error = "truncated-frame";
            return false;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > IpcProtocol.MaxJobMessageBytes)
        {
            error = "frame-length";
            return false;
        }

        var body = new byte[length];
        if (!TryReadExactly(input, body))
        {
            error = "truncated-frame";
            return false;
        }

        WorkerRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(body, IpcJsonContext.Default.WorkerRequest);
        }
        catch (JsonException)
        {
            error = "invalid-request";
            return false;
        }
        catch (NotSupportedException)
        {
            error = "invalid-request";
            return false;
        }

        if (parsed is null)
        {
            error = "invalid-request";
            return false;
        }

        if (parsed.Protocol != IpcProtocol.Version)
        {
            error = "protocol-version";
            return false;
        }

        request = parsed;
        error = "";
        return true;
    }

    public static void WriteResult(Stream output, WorkerResult result)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(result, IpcJsonContext.Default.WorkerResult);
        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        output.Write(header);
        output.Write(body);
        output.Flush();
    }

    public static bool TryReadThumbnailRequest(Stream input, [NotNullWhen(true)] out ThumbnailRequest? request, [NotNullWhen(true)] out byte[]? encoded, out string error)
    {
        request = null;
        encoded = null;
        Span<byte> header = stackalloc byte[HeaderBytes];
        var first = ReadUpTo(input, header);
        if (first == 0)
        {
            error = "end";
            return false;
        }

        if (first < HeaderBytes)
        {
            error = "truncated-frame";
            return false;
        }

        if (!TryReadBody(input, BinaryPrimitives.ReadInt32LittleEndian(header), 1, IpcProtocol.MaxMediaHeaderBytes, out var body, out error))
        {
            return false;
        }

        try
        {
            request = JsonSerializer.Deserialize(body, IpcJsonContext.Default.ThumbnailRequest);
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null || request.EncodedBytes is < 0 or > IpcProtocol.MaxMediaPayloadBytes)
        {
            request = null;
            error = "invalid-request";
            return false;
        }

        if (!TryReadExactly(input, header))
        {
            request = null;
            error = "truncated-frame";
            return false;
        }

        if (!TryReadBody(input, BinaryPrimitives.ReadInt32LittleEndian(header), 0, IpcProtocol.MaxMediaPayloadBytes, out encoded, out error))
        {
            request = null;
            return false;
        }

        if (encoded.Length != request.EncodedBytes)
        {
            request = null;
            encoded = null;
            error = "payload-length";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryReadPayload(Stream input, int declared, [NotNullWhen(true)] out byte[]? payload, out string error)
    {
        payload = null;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (!TryReadExactly(input, header))
        {
            error = "truncated-frame";
            return false;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length != declared)
        {
            error = "payload-length";
            return false;
        }

        return TryReadBody(input, length, 0, IpcProtocol.MaxMediaPayloadBytes, out payload, out error);
    }

    public static void WriteThumbnailResult(Stream output, ThumbnailResult result, ReadOnlySpan<byte> pixels) =>
        WriteAnswer(output, JsonSerializer.SerializeToUtf8Bytes(result, IpcJsonContext.Default.ThumbnailResult), pixels);

    public static void WriteSoundResult(Stream output, SoundResult result, ReadOnlySpan<byte> pcm) =>
        WriteAnswer(output, JsonSerializer.SerializeToUtf8Bytes(result, IpcJsonContext.Default.SoundResult), pcm);

    private static void WriteAnswer(Stream output, ReadOnlySpan<byte> body, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        output.Write(header);
        output.Write(body);
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        output.Write(header);
        output.Write(payload);
        output.Flush();
    }

    private static bool TryReadBody(Stream input, int length, int minimum, int maximum, [NotNullWhen(true)] out byte[]? body, out string error)
    {
        body = null;
        if (length < minimum || length > maximum)
        {
            error = "frame-length";
            return false;
        }

        var read = new byte[length];
        if (!TryReadExactly(input, read))
        {
            error = "truncated-frame";
            return false;
        }

        body = read;
        error = "";
        return true;
    }

    private static int ReadUpTo(Stream input, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = input.Read(buffer[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool TryReadExactly(Stream input, Span<byte> buffer)
    {
        try
        {
            input.ReadExactly(buffer);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }
}
