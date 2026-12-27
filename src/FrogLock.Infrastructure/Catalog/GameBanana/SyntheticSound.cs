namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal static class SyntheticSound
{
    private const int FrameBytes = 417;

    private const int Frames = 77;

    public static byte[] Bytes { get; } = Build();

    private static byte[] Build()
    {
        var mp3 = new byte[Frames * FrameBytes];
        for (var frame = 0; frame < Frames; frame++)
        {
            new byte[] { 0xFF, 0xFB, 0x90, 0x64 }.CopyTo(mp3, frame * FrameBytes);
        }

        return mp3;
    }
}
