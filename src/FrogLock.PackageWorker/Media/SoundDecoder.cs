using System.Buffers.Binary;
using FrogLock.Contracts.Ipc.V1;
using NLayer;
using NVorbis;

namespace FrogLock.PackageWorker.Media;

internal sealed record DecodedSound(SoundResult Result, byte[] Pcm);

internal static class SoundDecoder
{
    private const int MinSampleRate = 8000;

    private const int MaxSampleRate = 48000;

    public static DecodedSound Decode(byte[] encoded, SoundLimits limits)
    {
        if (encoded.Length > limits.MaxEncodedBytes)
        {
            return Rejected(SoundProblem.EncodedTooLarge);
        }

        var pcm = new MemoryStream();
        var (rate, channels) = (0, 0);
        try
        {
            if (IsMp3(encoded))
            {
                using var mp3 = new MpegFile(new MemoryStream(encoded, writable: false));
                (rate, channels) = (mp3.SampleRate, mp3.Channels);
                if (IsSupported(rate, channels))
                {
                    Copy(mp3.ReadSamples, pcm, channels, limits.MaxPcmBytes);
                }
            }
            else if (encoded.AsSpan().StartsWith("OggS"u8))
            {
                using var vorbis = new VorbisReader(new MemoryStream(encoded, writable: false), closeOnDispose: true);
                (rate, channels) = (vorbis.SampleRate, vorbis.Channels);
                if (IsSupported(rate, channels))
                {
                    Copy(vorbis.ReadSamples, pcm, channels, limits.MaxPcmBytes);
                }
            }
            else
            {
                return Rejected(SoundProblem.UnsupportedFormat);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
        }

        if (rate != 0 && !IsSupported(rate, channels))
        {
            return Rejected(SoundProblem.UnsupportedFormat);
        }

        return pcm.Length == 0
            ? Rejected(SoundProblem.Corrupt)
            : new DecodedSound(new SoundResult { Outcome = SoundOutcome.Completed, SampleRate = rate, Channels = channels }, pcm.ToArray());
    }

    private static bool IsSupported(int rate, int channels) => rate is >= MinSampleRate and <= MaxSampleRate && channels is 1 or 2;

    private static bool IsMp3(ReadOnlySpan<byte> encoded) =>
        encoded.Length >= 4 && (encoded.StartsWith("ID3"u8) || (encoded[0] == 0xFF && (encoded[1] & 0xE6) == 0xE2));

    private static void Copy(Func<float[], int, int, int> read, MemoryStream pcm, int channels, int maxBytes)
    {
        var frameBytes = channels * sizeof(short);
        var left = maxBytes / frameBytes * channels;
        var samples = new float[4096 * channels];
        var bytes = new byte[samples.Length * sizeof(short)];
        while (left > 0)
        {
            var count = read(samples, 0, Math.Min(samples.Length, left));
            count -= count % channels;
            if (count <= 0)
            {
                return;
            }

            for (var at = 0; at < count; at++)
            {
                var value = float.IsNaN(samples[at]) ? 0f : Math.Clamp(samples[at], -1f, 1f);
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at * sizeof(short)), (short)(value * short.MaxValue));
            }

            pcm.Write(bytes, 0, count * sizeof(short));
            left -= count;
        }
    }

    private static DecodedSound Rejected(SoundProblem problem) =>
        new(new SoundResult { Outcome = SoundOutcome.Rejected, Problem = problem, SampleRate = 0, Channels = 0 }, []);
}
