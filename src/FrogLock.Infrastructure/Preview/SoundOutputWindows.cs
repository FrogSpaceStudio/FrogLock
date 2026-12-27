using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Preview;
using FrogLock.Infrastructure.Native;

namespace FrogLock.Infrastructure.Preview;

[SupportedOSPlatform("windows")]
internal sealed class SoundOutputWindows : ISoundOutput
{
    public ISoundPlayback Play(SoundClip clip, Action ended)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(ended);
        var result = WaveOut.TryStart(clip.SampleRate, clip.Channels, clip.Pcm, ended, out var wave);
        return result == 0 && wave is not null
            ? new Playback(wave)
            : throw new FailureException(new Failure(FailureCode.NoSoundOutput) { Detail = $"waveOut {result}" });
    }

    private sealed class Playback(WaveOut wave) : ISoundPlayback
    {
        public void Pause() => wave.Pause();

        public void Unpause() => wave.Restart();

        public void Dispose() => wave.Dispose();
    }
}
