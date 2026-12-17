using System.Buffers.Binary;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;

namespace FrogLock.Infrastructure.Inspection;

internal static class WorkerFrames
{
    private const int HeaderBytes = sizeof(int);

    public static void WriteRequest(Stream input, WorkerRequest request)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(request, IpcJsonContext.Default.WorkerRequest);
        if (body.Length > IpcProtocol.MaxJobMessageBytes)
        {
            throw new InvalidOperationException($"La petición ocupa {body.Length} bytes; el tope es {IpcProtocol.MaxJobMessageBytes}.");
        }

        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        input.Write(header);
        input.Write(body);
        input.Flush();
    }

    public static WorkerResult? ReadResult(Stream output)
    {
        try
        {
            Span<byte> header = stackalloc byte[HeaderBytes];
            output.ReadExactly(header);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length is <= 0 or > IpcProtocol.MaxJobMessageBytes)
            {
                return null;
            }

            var body = new byte[length];
            output.ReadExactly(body);
            var result = JsonSerializer.Deserialize(body, IpcJsonContext.Default.WorkerResult);
            return result is not null && result.Protocol == IpcProtocol.Version && Enum.IsDefined(result.Outcome) ? result : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            return null;
        }
    }
}
