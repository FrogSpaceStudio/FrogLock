using System.Buffers.Binary;
using System.Text;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Limits;
using SharpCompress.Crypto;

namespace FrogLock.PackageWorker.Archives;

internal sealed record RarEntry(string Name, bool IsDirectory, long Size, long PackedBytes, uint Crc, ProblemKind? Problem);

internal static class RarHeaders
{
    private const int MaxHeaderBytes = 2 << 20;

    private const int MainBlock = 1;
    private const int FileBlock = 2;
    private const int EncryptionBlock = 4;
    private const int EndBlock = 5;

    private static readonly byte[] _signature = "Rar!\x1A\x07\x01\x00"u8.ToArray();
    private static readonly byte[] _oldSignature = "Rar!\x1A\x07\x00"u8.ToArray();
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static List<RarEntry> Read(Stream archive, IReadOnlyList<string> container, ExtractionBudget budget)
    {
        archive.Position = 0;
        ReadSignature(archive, container);
        var entries = new List<RarEntry>();
        while (true)
        {
            var header = ReadHeader(archive, container);
            try
            {
                var fields = new Fields(header);
                var type = fields.Number();
                var flags = fields.Number();
                var extraBytes = (flags & 0x01) != 0 ? fields.Length() : 0;
                var dataBytes = (flags & 0x02) != 0 ? checked((long)fields.Number()) : 0;
                switch (type)
                {
                    case EncryptionBlock:
                        throw PackageStopException.Rejected(ProblemKind.Encrypted, container);
                    case MainBlock:
                        RejectKind(fields.Number(), container);
                        break;
                    case FileBlock:
                        budget.CountEntries(1, container);
                        if ((flags & 0x18) != 0)
                        {
                            throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
                        }

                        entries.Add(ReadEntry(fields, header.AsSpan(header.Length - extraBytes), dataBytes, container));
                        break;
                    case EndBlock:
                        if ((fields.Number() & 0x01) != 0)
                        {
                            throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
                        }

                        archive.Position = 0;
                        return entries;
                    default:
                        break;
                }

                if (dataBytes > archive.Length - archive.Position)
                {
                    throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
                }

                archive.Position += dataBytes;
            }
            catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
            {
                throw PackageStopException.Rejected(ProblemKind.CorruptArchive, container);
            }
        }
    }

    private static void ReadSignature(Stream archive, IReadOnlyList<string> container)
    {
        Span<byte> signature = stackalloc byte[_signature.Length];
        signature = signature[..archive.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false)];
        if (!signature.SequenceEqual(_signature))
        {
            throw PackageStopException.Rejected(
                signature.StartsWith(_oldSignature) ? ProblemKind.RarArchive : ProblemKind.CorruptArchive, container);
        }
    }

    private static byte[] ReadHeader(Stream archive, IReadOnlyList<string> container)
    {
        Span<byte> start = stackalloc byte[7];
        var at = archive.Position;
        start = start[..archive.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)];
        var sizeBytes = start.Length > 4 ? start[4..].IndexOfAnyInRange((byte)0, (byte)0x7F) + 1 : 0;
        if (sizeBytes == 0)
        {
            throw PackageStopException.Rejected(start.Length == 7 ? ProblemKind.CorruptArchive : ProblemKind.MultiVolume, container);
        }

        var size = 0;
        for (var i = 0; i < sizeBytes; i++)
        {
            size |= (start[4 + i] & 0x7F) << (7 * i);
        }

        if (size > MaxHeaderBytes)
        {
            throw PackageStopException.Rejected(ProblemKind.CorruptArchive, container);
        }

        var checkedBytes = new byte[sizeBytes + size];
        archive.Position = at + 4;
        if (archive.ReadAtLeast(checkedBytes, checkedBytes.Length, throwOnEndOfStream: false) < checkedBytes.Length)
        {
            throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
        }

        return Crc32Stream.Compute(Crc32Stream.DEFAULT_POLYNOMIAL, Crc32Stream.DEFAULT_SEED, checkedBytes) == BinaryPrimitives.ReadUInt32LittleEndian(start)
            ? checkedBytes[sizeBytes..]
            : throw PackageStopException.Rejected(ProblemKind.CorruptArchive, container);
    }

    private static void RejectKind(ulong archiveFlags, IReadOnlyList<string> container)
    {
        if ((archiveFlags & 0x01) != 0)
        {
            throw PackageStopException.Rejected(ProblemKind.MultiVolume, container);
        }

        if ((archiveFlags & 0x04) != 0)
        {
            throw PackageStopException.Rejected(ProblemKind.RarArchive, container);
        }
    }

    private static RarEntry ReadEntry(Fields fields, ReadOnlySpan<byte> extra, long packedBytes, IReadOnlyList<string> container)
    {
        var flags = fields.Number();
        var size = checked((long)fields.Number());
        var attributes = fields.Number();
        if ((flags & 0x02) != 0)
        {
            fields.Bytes(4);
        }

        var hasCrc = (flags & 0x04) != 0;
        var crc = hasCrc ? BinaryPrimitives.ReadUInt32LittleEndian(fields.Bytes(4)) : 0;
        var compression = fields.Number();
        var isFromUnix = fields.Number() == 1;
        var name = fields.Bytes(fields.Length());

        var problem = ExtraProblem(extra)
            ?? EntryAdmission.FileType(isFromUnix ? (int)(attributes & 0xFFFF) << 16 : (int)(attributes & 0xFFFF));
        if ((compression & 0x40) != 0)
        {
            throw PackageStopException.Rejected(ProblemKind.RarArchive, container);
        }

        var isDirectory = (flags & 0x01) != 0;
        var isUnknown = (flags & 0x08) != 0 || (compression & 0x3F) != 0;
        problem ??= isUnknown || (!isDirectory && size > 0 && !hasCrc) ? ProblemKind.RarArchive : null;
        string text;
        try
        {
            text = _utf8.GetString(name);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.UTF8.GetString(name);
            problem = ProblemKind.InvalidName;
        }

        if (problem is null && (128L << 10) << (int)((compression >> 10) & 0x0F) > SharpCompressGuard.MaxDictionaryBytes)
        {
            throw PackageStopException.Incomplete(ProblemKind.DictionaryTooLarge, [.. container, text]);
        }

        var isEmpty = isDirectory || size == 0;
        return new RarEntry(text, isDirectory, size, packedBytes, isEmpty ? 0 : crc, name.IsEmpty ? ProblemKind.InvalidName : problem);
    }

    private static ProblemKind? ExtraProblem(ReadOnlySpan<byte> extra)
    {
        ProblemKind? problem = null;
        var records = new Fields(extra);
        while (!records.IsAtEnd)
        {
            var record = new Fields(records.Bytes(records.Length()));
            problem ??= record.Number() switch
            {
                1 => ProblemKind.Encrypted,
                4 => ProblemKind.RarArchive,
                5 => ProblemKind.Link,
                _ => null,
            };
        }

        return problem;
    }

    private ref struct Fields(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _rest = bytes;

        public readonly bool IsAtEnd => _rest.IsEmpty;

        public ulong Number()
        {
            var value = 0UL;
            for (var i = 0; i < 10; i++)
            {
                value |= (ulong)(_rest[i] & 0x7F) << (7 * i);
                if (_rest[i] < 0x80)
                {
                    _rest = _rest[(i + 1)..];
                    return value;
                }
            }

            throw new OverflowException();
        }

        public int Length() => checked((int)Number());

        public ReadOnlySpan<byte> Bytes(int count)
        {
            var bytes = _rest[..count];
            _rest = _rest[count..];
            return bytes;
        }
    }
}
