using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.FileSystem;

[SupportedOSPlatform("windows")]
internal static class DurableFile
{
    public const string TemporarySuffix = ".froglock-tmp";

    private const int BufferSize = 1 << 20;

    public static void Write(string path, ReadOnlySpan<byte> content, Action<string>? onStep = null)
    {
        var temporary = path + TemporarySuffix;
        File.Delete(temporary);
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        onStep?.Invoke("temporary-written");
        Native.FileSystem.MoveWriteThrough(temporary, path, replaceExisting: true);
        onStep?.Invoke("replaced");
    }

    public static void Copy(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
        using var output = new FileStream(destination, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 0,
            PreallocationSize = input.Length,
        });
        input.CopyTo(output, BufferSize);
        output.Flush(flushToDisk: true);
    }

    public static void Move(string source, string destination) =>
        Native.FileSystem.MoveWriteThrough(source, destination, replaceExisting: false);

    public static void Flush(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        stream.Flush(flushToDisk: true);
    }
}
