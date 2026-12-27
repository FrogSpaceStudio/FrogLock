using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Media;
using FrogLock.PackageWorker.Protocol;

namespace FrogLock.PackageWorker.Jobs;

internal static class SoundJob
{
    public static int Run(SoundRequest request, Stream input, Stream output)
    {
        if (!request.Limits.IsWithinDefault())
        {
            Console.Error.WriteLine("sound: limits");
            return 1;
        }

        if (!Frames.TryReadPayload(input, request.EncodedBytes, out var encoded, out var error))
        {
            Console.Error.WriteLine($"sound: {error}");
            return 1;
        }

        var decoded = SoundDecoder.Decode(encoded, request.Limits);
        Frames.WriteSoundResult(output, decoded.Result, decoded.Pcm);
        return 0;
    }
}
