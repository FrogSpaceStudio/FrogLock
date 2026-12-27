
namespace FrogLock.Core.Preview;

public interface ISoundWorker
{
    Task<SoundClip> DecodeAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken);
}

public interface ISoundSource
{
    Task<byte[]> FetchAsync(Uri sound, CancellationToken cancellationToken);
}

public interface ISoundOutput
{
    ISoundPlayback Play(SoundClip clip, Action ended);
}

public interface ISoundPlayback : IDisposable
{
    void Pause();

    void Unpause();
}
