using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Media;
using FrogLock.PackageWorker.Protocol;

namespace FrogLock.PackageWorker.Jobs;

internal static class ThumbnailJob
{
    public static int Run(MediaRequest session, Stream input, Stream output)
    {
        if (!session.Limits.IsWithinDefault())
        {
            Console.Error.WriteLine("media: limits");
            return 1;
        }

        while (true)
        {
            if (!Frames.TryReadThumbnailRequest(input, out var request, out var encoded, out var error))
            {
                if (error == "end")
                {
                    return 0;
                }

                Console.Error.WriteLine($"media: {error}");
                return 1;
            }

            var decoded = ThumbnailDecoder.Decode(request, encoded, session.Limits);
            Frames.WriteThumbnailResult(output, decoded.Result, decoded.Pixels);
        }
    }
}
