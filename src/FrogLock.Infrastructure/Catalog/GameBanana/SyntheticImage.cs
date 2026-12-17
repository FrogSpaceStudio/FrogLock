using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal static class SyntheticImage
{
    public const int Width = 640;
    public const int Height = 360;

    private static readonly (int Dark, int Light, int Accent)[] _palettes =
    [
        (0x1B2A3A, 0x3E6A7C, 0xE8B04B),
        (0x2A1F33, 0x6B4E7A, 0x7FD1B9),
        (0x13302A, 0x3F7F62, 0xF2E3C6),
        (0x3A1E1A, 0x9A4B38, 0xF5D58A),
        (0x1E2433, 0x52617F, 0xEF8E6A),
        (0x24301C, 0x6F8B4A, 0xD8C8F0),
    ];

    public static byte[] Build(string name)
    {
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        var (dark, light, accent) = _palettes[seed[0] % _palettes.Length];
        var circleX = 140 + (seed[1] * 360 / 255);
        var circleY = 90 + (seed[2] * 180 / 255);
        var radius = 70 + (seed[3] % 60);
        var stripes = 6 + (seed[4] % 10);
        var raw = new byte[Height * ((Width * 3) + 1)];
        var at = 0;
        for (var y = 0; y < Height; y++)
        {
            raw[at++] = 0;
            for (var x = 0; x < Width; x++)
            {
                var t = (x + y) / (double)(Width + Height);
                var color = Mix(dark, light, t);
                var dx = x - circleX;
                var dy = y - circleY;
                var distance = Math.Sqrt((dx * dx) + (dy * dy));
                if (distance < radius)
                {
                    color = Mix(accent, light, distance / radius * 0.35);
                }
                else if ((x - (2 * y) + 4000) / stripes % 3 == 0 && y > Height / 2)
                {
                    color = Mix(color, accent, 0.18);
                }

                raw[at++] = (byte)(color >> 16);
                raw[at++] = (byte)(color >> 8);
                raw[at++] = (byte)color;
            }
        }

        var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static int Mix(int from, int to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        var r = (int)Math.Round(((from >> 16) & 0xFF) + ((((to >> 16) & 0xFF) - ((from >> 16) & 0xFF)) * amount));
        var g = (int)Math.Round(((from >> 8) & 0xFF) + ((((to >> 8) & 0xFF) - ((from >> 8) & 0xFF)) * amount));
        var b = (int)Math.Round((from & 0xFF) + (((to & 0xFF) - (from & 0xFF)) * amount));
        return (r << 16) | (g << 8) | b;
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(number, SyntheticArchive.Crc32(typed));
        png.Write(number);
    }
}
