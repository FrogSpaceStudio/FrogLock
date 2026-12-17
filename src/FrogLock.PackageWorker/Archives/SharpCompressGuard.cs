using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace FrogLock.PackageWorker.Archives;

internal static class SharpCompressGuard
{
    public const long MaxDictionaryBytes = 64L << 20;

    static SharpCompressGuard()
    {
        DictionarySizeLimits.Lzma = MaxDictionaryBytes;
        DictionarySizeLimits.Lzma2 = MaxDictionaryBytes;
        DictionarySizeLimits.ZStandard = MaxDictionaryBytes;
    }

    public static ReaderOptions Options { get; } = new() { LeaveStreamOpen = true, LookForHeader = false };

    public static IEnumerable<ArchiveMember> Files(IReader reader, IReadOnlyList<string> container, Func<IEntry, long> compressedBytes)
    {
        while (Run(reader.MoveToNextEntry, container))
        {
            var entry = reader.Entry;
            if (entry.IsDirectory)
            {
                continue;
            }

            var basis = compressedBytes(entry);
            IReadOnlyList<string> label = [.. container, entry.Key ?? ""];
            var content = new GuardedStream(Run(reader.OpenEntryStream, label), exception => Translate(exception, label));
            var read = false;
            try
            {
                yield return new ArchiveMember(label, basis, content);
                read = true;
            }
            finally
            {
                if (!read)
                {
                    reader.Cancel();
                }

                content.Dispose();
            }
        }
    }

    public static T Run<T>(Func<T> read, IReadOnlyList<string> label)
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (Translate(exception, label) is { } stop)
        {
            throw stop;
        }
    }

    public static PackageStopException? Translate(Exception exception, IReadOnlyList<string> label) => exception switch
    {
        PackageStopException or OutOfMemoryException => null,
        CryptographicException => PackageStopException.Rejected(ProblemKind.Encrypted, label),
        MultiVolumeExtractionException or MultipartStreamRequiredException => PackageStopException.Rejected(ProblemKind.MultiVolume, label),
        NotSupportedException => PackageStopException.Rejected(ProblemKind.Unsupported, label),
        InvalidFormatException when IsDictionaryLimit(exception.Message) => PackageStopException.Incomplete(ProblemKind.DictionaryTooLarge, label),
        _ => PackageStopException.Rejected(ProblemKind.CorruptArchive, label),
    };

    private static bool IsDictionaryLimit(string message) =>
        message.Contains("dictionary", StringComparison.OrdinalIgnoreCase)
        || message.Contains("window size", StringComparison.OrdinalIgnoreCase);
}
