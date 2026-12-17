using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace FrogLock.Setup;

internal static class EmbeddedPackage
{
    public const string Marker = "FrogLockPackage1";

    private const int TrailerLength = 8 + 32 + 16;

    private const int SearchWindow = 1024 * 1024;

    private static readonly byte[] _marker = Encoding.ASCII.GetBytes(Marker);

    public static Payload? Find(string executable)
    {
        using var file = File.OpenRead(executable);
        var window = (int)Math.Min(SearchWindow, file.Length);
        var tail = new byte[window];
        file.Seek(-window, SeekOrigin.End);
        file.ReadExactly(tail);
        var at = tail.AsSpan().LastIndexOf(_marker);
        if (at < TrailerLength - _marker.Length)
        {
            return null;
        }

        var trailerStart = file.Length - window + at - (TrailerLength - _marker.Length);
        var length = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(at - 40, 8));
        var hash = Convert.ToHexStringLower(tail.AsSpan(at - 32, 32));
        return length > 0 && length <= trailerStart ? new Payload(executable, trailerStart - length, length, hash) : null;
    }

    public static void Append(string executable, string zip, string output)
    {
        using var target = File.Create(output);
        using (var source = File.OpenRead(executable))
        {
            source.CopyTo(target);
        }

        byte[] hash;
        long length;
        using (var source = File.OpenRead(zip))
        {
            length = source.Length;
            hash = SHA256.HashData(source);
            source.Position = 0;
            source.CopyTo(target);
        }

        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(size, length);
        target.Write(size);
        target.Write(hash);
        target.Write(_marker);
    }

    internal sealed record Payload(string Executable, long Offset, long Length, string Sha256)
    {
        public string Extract(string folder, Action<int, int>? progress = null)
        {
            using var file = File.OpenRead(Executable);
            using (var region = new Region(file, Offset, Length))
            {
                if (Convert.ToHexStringLower(SHA256.HashData(region)) != Sha256)
                {
                    throw new SetupRefusedException(Refusal.PackageDamaged, Path.GetFileName(Executable));
                }
            }

            using (var region = new Region(file, Offset, Length))
            using (var archive = new ZipArchive(region, ZipArchiveMode.Read))
            {
                var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
                var done = 0;
                foreach (var entry in archive.Entries)
                {
                    var destination = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new SetupRefusedException(Refusal.PackageDamaged, Path.GetFileName(Executable));
                    }

                    if (entry.FullName.EndsWith('/'))
                    {
                        Directory.CreateDirectory(destination);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        entry.ExtractToFile(destination);
                    }

                    progress?.Invoke(++done, archive.Entries.Count);
                }
            }

            return new[] { folder }.Concat(Directory.EnumerateDirectories(folder))
                .FirstOrDefault(candidate => File.Exists(Path.Combine(candidate, Checksums.FileName)))
                ?? throw new SetupRefusedException(Refusal.PackageDamaged, Path.GetFileName(Executable));
        }
    }

    private sealed class Region(Stream inner, long offset, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = Math.Clamp(value, 0, length);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var wanted = (int)Math.Min(buffer.Length, length - _position);
            if (wanted <= 0)
            {
                return 0;
            }

            inner.Position = offset + _position;
            var read = inner.Read(buffer[..wanted]);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
