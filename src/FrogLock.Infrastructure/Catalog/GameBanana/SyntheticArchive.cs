using System.Buffers.Binary;
using System.Text;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal static class SyntheticArchive
{
    public const string AuthorOptOut = ".disable_gb1click";

    private const uint VpkSignature = 0x55AA1234;
    private const int VpkHeaderBytes = 28;
    private const int ZipLocalHeaderBytes = 30;
    private const int ZipCentralHeaderBytes = 46;
    private const int ZipEndBytes = 22;
    private const ushort Utf8Flag = 0x0800;

    private const ushort DosDate = ((2026 - 1980) << 9) | (12 << 5) | 1;

    public static byte[] Build(string fileName, long size, bool authorOptOut = false, IReadOnlyList<string>? variants = null)
    {
        var stem = Stem(fileName);
        IReadOnlyList<(string Name, string Texture)> vpks = variants is { Count: > 0 }
            ? [.. variants.Select(variant => ($"{stem}/{Stem(variant)}/pak01_dir.vpk", $"{stem}_{Stem(variant)}"))]
            : [($"{stem}/pak01_dir.vpk", stem)];
        var names = vpks.Select(vpk => vpk.Name).Concat(authorOptOut ? [AuthorOptOut] : []).ToList();
        var overhead = names.Sum(name => ZipLocalHeaderBytes + ZipCentralHeaderBytes + (2 * Encoding.UTF8.GetByteCount(name))) + ZipEndBytes;
        var share = (size - overhead) / vpks.Count;
        var items = vpks.Select(vpk => (vpk.Name, Vpk(vpk.Texture, share))).ToList();
        if (authorOptOut)
        {
            items.Add((AuthorOptOut, []));
        }

        return Zip(items);
    }

    private static byte[] Vpk(string texture, long size)
    {
        var treeLength = Tree(texture, 0, 0).Length;
        var data = Filler(texture, (int)Math.Clamp(size - VpkHeaderBytes - treeLength, 16, int.MaxValue - 1024));
        var tree = Tree(texture, Crc32(data), data.Length);
        var vpk = new byte[VpkHeaderBytes + tree.Length + data.Length];
        var span = vpk.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, VpkSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)tree.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)data.Length);
        tree.CopyTo(span[VpkHeaderBytes..]);
        data.CopyTo(span[(VpkHeaderBytes + tree.Length)..]);
        return vpk;
    }

    private static string Stem(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var clean = new string([.. stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? char.ToLowerInvariant(c) : '_')]);
        return clean.Length == 0 ? "mod" : clean;
    }

    private static byte[] Tree(string stem, uint crc, int length)
    {
        using var tree = new MemoryStream();
        Write(tree, "vtex_c");
        Write(tree, "materials/froglock_ejemplo");
        Write(tree, stem);
        UInt32(tree, crc);
        UInt16(tree, 0);
        UInt16(tree, 0x7FFF);
        UInt32(tree, 0);
        UInt32(tree, (uint)length);
        UInt16(tree, 0xFFFF);
        Write(tree, "");
        Write(tree, "");
        Write(tree, "");
        return tree.ToArray();

        static void Write(Stream stream, string value)
        {
            stream.Write(Encoding.UTF8.GetBytes(value));
            stream.WriteByte(0);
        }
    }

    private static byte[] Filler(string seed, int length)
    {
        var bytes = new byte[length];
        var state = 2166136261u;
        foreach (var c in seed)
        {
            state = (state ^ c) * 16777619u;
        }

        for (var i = 0; i < bytes.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            bytes[i] = (byte)state;
        }

        return bytes;
    }

    private static byte[] Zip(List<(string Name, byte[] Data)> items)
    {
        using var zip = new MemoryStream();
        using var central = new MemoryStream();
        foreach (var (name, data) in items)
        {
            var nameBytes = Encoding.UTF8.GetBytes(name);
            var offset = (uint)zip.Position;
            var crc = Crc32(data);
            UInt32(zip, 0x04034B50);
            UInt16(zip, 20);
            Common(zip, crc, data.Length, nameBytes.Length);
            zip.Write(nameBytes);
            zip.Write(data);

            UInt32(central, 0x02014B50);
            UInt16(central, 20);
            UInt16(central, 20);
            Common(central, crc, data.Length, nameBytes.Length);
            UInt16(central, 0);
            UInt16(central, 0);
            UInt16(central, 0);
            UInt32(central, 0);
            UInt32(central, offset);
            central.Write(nameBytes);
        }

        var centralOffset = (uint)zip.Position;
        central.Position = 0;
        central.CopyTo(zip);
        UInt32(zip, 0x06054B50);
        UInt16(zip, 0);
        UInt16(zip, 0);
        UInt16(zip, (ushort)items.Count);
        UInt16(zip, (ushort)items.Count);
        UInt32(zip, (uint)central.Length);
        UInt32(zip, centralOffset);
        UInt16(zip, 0);
        return zip.ToArray();

        static void Common(Stream stream, uint crc, int length, int nameLength)
        {
            UInt16(stream, Utf8Flag);
            UInt16(stream, 0);
            UInt16(stream, 0);
            UInt16(stream, DosDate);
            UInt32(stream, crc);
            UInt32(stream, (uint)length);
            UInt32(stream, (uint)length);
            UInt16(stream, (ushort)nameLength);
            UInt16(stream, 0);
        }
    }

    private static void UInt16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void UInt32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var value = uint.MaxValue;
        foreach (var b in data)
        {
            value = _crcTable[(value ^ b) & 0xFF] ^ (value >> 8);
        }

        return ~value;
    }

    private static readonly uint[] _crcTable = [.. Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++)
        {
            c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }

        return c;
    })];
}
