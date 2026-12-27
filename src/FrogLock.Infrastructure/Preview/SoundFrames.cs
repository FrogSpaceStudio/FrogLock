using System.Buffers.Binary;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Contracts.Json;
using FrogLock.Core.Preview;

namespace FrogLock.Infrastructure.Preview;

internal sealed record SoundAnswer(SoundClip? Clip, SoundProblem? Problem);

internal static class SoundFrames
{
    private const int HeaderBytes = sizeof(int);

    public static void WritePayload(Stream input, ReadOnlySpan<byte> encoded)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, encoded.Length);
        input.Write(header);
        input.Write(encoded);
        input.Flush();
    }

    public static SoundAnswer ReadAnswer(Stream output)
    {
        var headerLength = ReadLength(output);
        if (headerLength is < 1 or > IpcProtocol.MaxMediaHeaderBytes)
        {
            throw new InvalidDataException($"cabecera de {headerLength} bytes");
        }

        var body = new byte[headerLength];
        output.ReadExactly(body);
        SoundResult? result;
        try
        {
            result = JsonSerializer.Deserialize(body, IpcJsonContext.Default.SoundResult);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("la cabecera no cumple el esquema");
        }

        if (result is null || !Enum.IsDefined(result.Outcome) || (result.Problem is { } problem && !Enum.IsDefined(problem))
            || result.Outcome == SoundOutcome.Completed != result.Problem is null)
        {
            throw new InvalidDataException("la cabecera no responde a la petición");
        }

        var length = ReadLength(output);
        if (length is < 0 or > IpcProtocol.MaxSoundPayloadBytes || (result.Problem is not null && length != 0))
        {
            throw new InvalidDataException($"{length} bytes de PCM con {result.Outcome}");
        }

        if (result.Problem is not null)
        {
            return new SoundAnswer(null, result.Problem);
        }

        var pcm = new byte[length];
        output.ReadExactly(pcm);
        return new SoundAnswer(SoundClip.FromPcm(result.SampleRate, result.Channels, pcm, out var invalid) ?? throw new InvalidDataException(invalid), null);
    }

    private static int ReadLength(Stream output)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        output.ReadExactly(header);
        return BinaryPrimitives.ReadInt32LittleEndian(header);
    }
}
