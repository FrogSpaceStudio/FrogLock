using System.Buffers.Binary;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Limits;
using SharpCompress.Archives.SevenZip;

namespace FrogLock.PackageWorker.Archives;

internal static class SevenZipEntryReader
{
    private const int SignatureHeaderBytes = 32;

    public static IEnumerable<ArchiveMember> Read(Stream archive, IReadOnlyList<string> container, ExtractionBudget budget)
    {
        RejectFirstVolume(archive, container);
        using var sevenZip = SharpCompressGuard.Run(() => SevenZipArchive.OpenArchive(archive, SharpCompressGuard.Options), container);
        var entries = SharpCompressGuard.Run(() => sevenZip.Entries.Cast<SevenZipArchiveEntry>().ToList(), container);
        budget.CountEntries(entries.Count, container);
        var files = EntryAdmission.Admit(entries, Header, container, budget.Limits);
        var declaredBytes = files.Aggregate(Int128.Zero, (sum, file) => sum + file.Size);

        using var reader = SharpCompressGuard.Run(sevenZip.ExtractAllEntries, container);
        foreach (var member in SharpCompressGuard.Files(reader, container, entry => Share(archive.Length, entry.Size, declaredBytes)))
        {
            yield return member;
        }
    }

    private static long Share(long archiveBytes, long entryBytes, Int128 declaredBytes) =>
        declaredBytes <= 0 ? 0 : (long)(archiveBytes * (Int128)entryBytes / declaredBytes);

    private static EntryHeader Header(SevenZipArchiveEntry entry) => new(
        entry.Key ?? "",
        entry.IsDirectory,
        entry.IsEncrypted ? ProblemKind.Encrypted
            : entry.IsAnti ? ProblemKind.Unsupported
            : EntryAdmission.FileType(entry.ExtendedAttrib ?? 0));

    private static void RejectFirstVolume(Stream archive, IReadOnlyList<string> container)
    {
        Span<byte> signature = stackalloc byte[SignatureHeaderBytes];
        archive.Position = 0;
        var length = archive.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        archive.Position = 0;
        if (length < signature.Length || BinaryPrimitives.ReadUInt32LittleEndian(signature[8..]) != Crc32(signature[12..]))
        {
            return;
        }

        var nextHeaderOffset = BinaryPrimitives.ReadUInt64LittleEndian(signature[12..]);
        var nextHeaderSize = BinaryPrimitives.ReadUInt64LittleEndian(signature[20..]);
        var available = (ulong)(archive.Length - SignatureHeaderBytes);
        if (nextHeaderOffset > available || nextHeaderSize > available - nextHeaderOffset)
        {
            throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
        }
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320 & (0u - (crc & 1)));
            }
        }

        return ~crc;
    }
}
