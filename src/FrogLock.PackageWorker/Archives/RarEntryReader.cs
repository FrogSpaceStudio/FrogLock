using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.PackageWorker.Jobs;
using FrogLock.PackageWorker.Limits;
using SharpCompress.Crypto;

namespace FrogLock.PackageWorker.Archives;

internal static class RarEntryReader
{
    private static readonly Lazy<string?> _library = new(() => Check(InitialToken.TryLoad(InitialToken.RarImports), Sample));

    public static string? Library => _library.Value;

    internal static ReadOnlySpan<byte> Sample =>
    [
        0x52, 0x61, 0x72, 0x21, 0x1a, 0x07, 0x01, 0x00, 0x33, 0x92, 0xb5, 0xe5, 0x0a, 0x01, 0x05, 0x06, 0x00, 0x05, 0x01, 0x01,
        0x80, 0x80, 0x00, 0x62, 0xdc, 0x72, 0x27, 0x1c, 0x02, 0x02, 0xce, 0x00, 0x04, 0xf8, 0x01, 0x20, 0x62, 0xc5, 0x1d, 0x7c,
        0x80, 0x05, 0x00, 0x0c, 0x66, 0x72, 0x6f, 0x67, 0x6c, 0x6f, 0x63, 0x6b, 0x2e, 0x74, 0x78, 0x74, 0xc2, 0xd3, 0x4b, 0x35,
        0x53, 0x43, 0x2f, 0x93, 0x3c, 0x55, 0xe0, 0x45, 0x66, 0x00, 0x52, 0x54, 0x55, 0x29, 0x2e, 0xe0, 0x1a, 0x14, 0x40, 0x8e,
        0x17, 0x74, 0x4a, 0x4d, 0xfe, 0x8e, 0xa2, 0x61, 0x33, 0x09, 0x69, 0xa4, 0xdf, 0xd7, 0xf2, 0x9f, 0x60, 0x3e, 0xc8, 0xf5,
        0x65, 0xef, 0x65, 0xe7, 0xc1, 0xe9, 0x20, 0xbd, 0x08, 0x89, 0x6a, 0x28, 0xfd, 0x19, 0x03, 0xa7, 0x05, 0xa2, 0xe7, 0x70,
        0x6f, 0x3f, 0xba, 0x5a, 0xb8, 0x8f, 0x1a, 0x31, 0x2d, 0x25, 0x9e, 0x43, 0x18, 0x60, 0x1d, 0x77, 0x56, 0x51, 0x03, 0x05,
        0x04, 0x00,
    ];

    public static IEnumerable<ArchiveMember> Read(Stream archive, IReadOnlyList<string> container, ExtractionBudget budget)
    {
        var entries = RarHeaders.Read(archive, container, budget);
        EntryAdmission.Admit(entries, entry => new EntryHeader(entry.Name, entry.IsDirectory, entry.Problem), container, budget.Limits);
        return Library is null
            ? throw PackageStopException.Rejected(ProblemKind.RarReaderMissing, container)
            : Contents(archive, entries, container);
    }

    internal static IEnumerable<ArchiveMember> Contents(Stream archive, IReadOnlyList<RarEntry> entries, IReadOnlyList<string> container)
    {
        using var library = new LibraryReader(archive, container);
        foreach (var entry in entries)
        {
            if (!library.MoveNext() || library.IsDirectory != entry.IsDirectory || !IsSameName(library.Name, entry.Name))
            {
                throw Damaged(container);
            }

            if (!entry.IsDirectory)
            {
                IReadOnlyList<string> label = [.. container, entry.Name];
                yield return new ArchiveMember(label, entry.PackedBytes, entry.Size == 0 ? Stream.Null : new EntryContent(library, entry, label));
            }
        }

        if (library.MoveNext())
        {
            throw Damaged(container);
        }
    }

    internal static string? Check(bool loaded, ReadOnlySpan<byte> sample)
    {
        if (!loaded)
        {
            return null;
        }

        try
        {
            using var archive = new MemoryStream(sample.ToArray());
            foreach (var member in Contents(archive, [new("froglock.txt", IsDirectory: false, Size: 248, PackedBytes: 78, Crc: 0x7C1DC562, Problem: null)], []))
            {
                member.Content.CopyTo(Stream.Null);
            }

            return Marshal.PtrToStringUTF8(SystemLibarchive.VersionDetails())?.Split(' ') is [var name, var version, ..] ? $"{name} {version}" : null;
        }
        catch (Exception exception) when (exception is PackageStopException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static bool IsSameName(string? seen, string name)
    {
        try
        {
            return seen == name || seen?.Normalize() == name.Normalize();
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static PackageStopException Damaged(IReadOnlyList<string> label) => PackageStopException.Rejected(ProblemKind.CorruptArchive, label);

    private sealed unsafe class LibraryReader : IDisposable
    {
        private const int BlockBytes = 1 << 16;

        private readonly Stream _source;
        private readonly IReadOnlyList<string> _container;
        private readonly byte[] _block = GC.AllocateUninitializedArray<byte>(BlockBytes, pinned: true);
        private readonly GCHandle _self;
        private readonly nint _archive;
        private ExceptionDispatchInfo? _failure;
        private bool _isOpen;

        public LibraryReader(Stream source, IReadOnlyList<string> container)
        {
            _source = source;
            _container = container;
            _archive = SystemLibarchive.ReadNew();
            if (_archive == 0)
            {
                throw new InsufficientMemoryException();
            }

            _self = GCHandle.Alloc(this);
        }

        public string? Name { get; private set; }

        public bool IsDirectory { get; private set; }

        public bool MoveNext()
        {
            if (!_isOpen)
            {
                _source.Position = 0;
                Demand(SystemLibarchive.SupportRar5(_archive));
                Demand(SystemLibarchive.Open(_archive, GCHandle.ToIntPtr(_self), 0, &OnRead, 0, 0));
                _isOpen = true;
            }

            var code = SystemLibarchive.NextHeader(_archive, out var entry);
            Demand(code);
            if (code == SystemLibarchive.Eof)
            {
                return false;
            }

            IsDirectory = SystemLibarchive.EntryFileType(entry) == SystemLibarchive.DirectoryType;
            var name = Marshal.PtrToStringUni(SystemLibarchive.EntryPathname(entry));
            Name = IsDirectory && name is [.., '/'] ? name[..^1] : name;
            return true;
        }

        public int Data(Span<byte> buffer)
        {
            fixed (byte* start = buffer)
            {
                var count = SystemLibarchive.ReadData(_archive, start, (nuint)buffer.Length);
                _failure?.Throw();
                return (int)count;
            }
        }

        public void Dispose()
        {
            _ = SystemLibarchive.ReadFree(_archive);
            _self.Free();
        }

        private void Demand(int code)
        {
            _failure?.Throw();
            if (code < SystemLibarchive.Warn)
            {
                throw Damaged(_container);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static nint OnRead(nint archive, nint clientData, void** buffer)
        {
            var reader = (LibraryReader)GCHandle.FromIntPtr(clientData).Target!;
            try
            {
                *buffer = Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(reader._block));
                return reader._source.Read(reader._block);
            }
            catch (Exception exception)
            {
                reader._failure = ExceptionDispatchInfo.Capture(exception);
                return SystemLibarchive.Fatal;
            }
        }
    }

    private sealed class EntryContent(LibraryReader library, RarEntry entry, IReadOnlyList<string> label) : Stream
    {
        private long _bytes;
        private uint _crc;
        private bool _isDone;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_isDone || buffer.IsEmpty)
            {
                return 0;
            }

            var count = library.Data(buffer);
            if (count > 0)
            {
                _bytes += count;
                _crc = Crc32Stream.Compute(Crc32Stream.DEFAULT_POLYNOMIAL, ~_crc, buffer[..count]);
                return _bytes <= entry.Size ? count : throw Damaged(label);
            }

            _isDone = count == 0 && _bytes == entry.Size && _crc == entry.Crc;
            return _isDone ? 0 : throw Damaged(label);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
