using System.IO.Compression;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Limits;

namespace FrogLock.PackageWorker.Archives;

internal static class ZipEntryReader
{
    public static IEnumerable<ArchiveMember> Read(Stream archive, IReadOnlyList<string> container, ExtractionBudget budget)
    {
        using var zip = Guard(() => new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true), container);
        var entries = Guard(() => zip.Entries, container);
        budget.CountEntries(entries.Count, container);
        foreach (var entry in EntryAdmission.Admit(entries, Header, container, budget.Limits))
        {
            IReadOnlyList<string> label = [.. container, entry.FullName];
            using var content = new GuardedStream(Guard(entry.Open, label), exception => Translate(exception, label));
            yield return new ArchiveMember(label, entry.CompressedLength, content);
        }
    }

    private static EntryHeader Header(ZipArchiveEntry entry) => new(
        entry.FullName,
        EntryNamePolicy.IsDirectory(entry.FullName),
        entry.IsEncrypted ? ProblemKind.Encrypted : EntryAdmission.FileType(entry.ExternalAttributes));

    private static T Guard<T>(Func<T> read, IReadOnlyList<string> label)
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

    private static PackageStopException? Translate(Exception exception, IReadOnlyList<string> label) =>
        exception is InvalidDataException or EndOfStreamException ? PackageStopException.Rejected(ProblemKind.CorruptArchive, label) : null;
}
