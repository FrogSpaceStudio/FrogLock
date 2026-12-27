namespace FrogLock.Core.Preview;

public sealed class SoundClip
{
    public const int MaxPcmBytes = 32 << 20;

    private const int MinSampleRate = 8000;

    private const int MaxSampleRate = 48000;

    private SoundClip(int sampleRate, int channels, byte[] pcm)
    {
        SampleRate = sampleRate;
        Channels = channels;
        Pcm = pcm;
    }

    public int SampleRate { get; }

    public int Channels { get; }

    public ReadOnlyMemory<byte> Pcm { get; }

    public static SoundClip? FromPcm(int sampleRate, int channels, byte[] pcm, out string problem)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        problem = sampleRate is < MinSampleRate or > MaxSampleRate || channels is not (1 or 2)
            ? $"{channels} canales a {sampleRate} Hz"
            : pcm.Length is 0 or > MaxPcmBytes || pcm.Length % (channels * sizeof(short)) != 0
                ? $"{pcm.Length} bytes de PCM para {channels} canales"
                : "";
        return problem.Length == 0 ? new SoundClip(sampleRate, channels, pcm) : null;
    }
}
