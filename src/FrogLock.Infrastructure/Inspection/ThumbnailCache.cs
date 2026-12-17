using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FrogLock.Core.Inspection.Media;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Inspection;

internal sealed partial class ThumbnailCache : IThumbnailCache
{
    public const long DefaultCapacityBytes = 300L << 20;

    private const int HeaderBytes = 16;
    private const int FormatVersion = 1;
    private const string Extension = ".bgra";
    private static readonly byte[] _magic = "FLTH"u8.ToArray();

    private readonly string _directory;
    private readonly long _capacity;
    private readonly TimeProvider _time;
    private readonly ILogger<ThumbnailCache> _logger;
    private readonly Lock _gate = new();
    private Dictionary<string, (long Bytes, DateTime UsedAt)>? _index;
    private long _total;

    public ThumbnailCache(string directory, long capacityBytes, TimeProvider time, ILogger<ThumbnailCache> logger)
    {
        _directory = directory;
        _capacity = capacityBytes;
        _time = time;
        _logger = logger;
    }

    public long TotalBytes
    {
        get
        {
            lock (_gate)
            {
                Index();
                return _total;
            }
        }
    }

    public async Task<Thumbnail?> GetAsync(ThumbnailKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        var name = NameOf(key);
        lock (_gate)
        {
            if (!Index().ContainsKey(name))
            {
                return null;
            }
        }

        var path = Path.Join(_directory, name);
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Forget(name, path);
            return null;
        }

        if (Parse(bytes) is not { } thumbnail)
        {
            InvalidLog(_logger, name);
            Forget(name, path);
            return null;
        }

        Touch(name, path);
        return thumbnail;
    }

    public async Task PutAsync(ThumbnailKey key, Thumbnail thumbnail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(thumbnail);
        var name = NameOf(key);
        var path = Path.Join(_directory, name);
        var temporary = path + ".tmp";
        var now = _time.GetUtcNow().UtcDateTime;
        var bytes = new byte[HeaderBytes + thumbnail.Pixels.Length];
        _magic.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), FormatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), thumbnail.Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), thumbnail.Height);
        thumbnail.Pixels.Span.CopyTo(bytes.AsSpan(HeaderBytes));
        try
        {
            Directory.CreateDirectory(_directory);
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
            File.SetLastWriteTimeUtc(path, now);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            NotSavedLog(_logger, exception);
            TryDelete(temporary);
            return;
        }

        lock (_gate)
        {
            var index = Index();
            if (index.Remove(name, out var previous))
            {
                _total -= previous.Bytes;
            }

            index[name] = (bytes.Length, now);
            _total += bytes.Length;
            Evict(index);
        }
    }

    public long Clear()
    {
        lock (_gate)
        {
            var index = Index();
            var before = _total;
            foreach (var name in index.Keys)
            {
                TryDelete(Path.Join(_directory, name));
            }

            _index = null;
            _total = 0;
            Index();
            return before - _total;
        }
    }

    internal static string NameOf(ThumbnailKey key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"{key.Source.AbsoluteUri}\n{key.Spec.MaxSide}\n{key.Spec.Blur}\n{key.Decoder}")))) + Extension;

    private static Thumbnail? Parse(byte[] bytes)
    {
        if (bytes.Length < HeaderBytes || !bytes.AsSpan(0, 4).SequenceEqual(_magic) || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)) != FormatVersion)
        {
            return null;
        }

        return Thumbnail.FromPixels(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)), BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)),
            bytes[HeaderBytes..], out _);
    }

    private Dictionary<string, (long Bytes, DateTime UsedAt)> Index()
    {
        if (_index is { } known)
        {
            return known;
        }

        var index = new Dictionary<string, (long, DateTime)>(StringComparer.Ordinal);
        var folder = new DirectoryInfo(_directory);
        if (folder.Exists)
        {
            foreach (var file in folder.EnumerateFiles())
            {
                if (file.Name.EndsWith(Extension, StringComparison.Ordinal))
                {
                    index[file.Name] = (file.Length, file.LastWriteTimeUtc);
                    _total += file.Length;
                }
                else
                {
                    TryDelete(file.FullName);
                }
            }
        }

        _index = index;
        Evict(index);
        return index;
    }

    private void Evict(Dictionary<string, (long Bytes, DateTime UsedAt)> index)
    {
        while (_total > _capacity && index.Count > 0)
        {
            var oldest = index.MinBy(entry => entry.Value.UsedAt);
            index.Remove(oldest.Key);
            _total -= oldest.Value.Bytes;
            TryDelete(Path.Join(_directory, oldest.Key));
        }
    }

    private void Touch(string name, string path)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        lock (_gate)
        {
            if (Index().TryGetValue(name, out var entry))
            {
                Index()[name] = (entry.Bytes, now);
            }
        }

        try
        {
            File.SetLastWriteTimeUtc(path, now);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Forget(string name, string path)
    {
        lock (_gate)
        {
            if (Index().Remove(name, out var entry))
            {
                _total -= entry.Bytes;
            }
        }

        TryDelete(path);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Una miniatura de la caché no cumple las invariantes y se borra: {Name}")]
    private static partial void InvalidLog(ILogger logger, string name);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo guardar una miniatura en la caché; se muestra igual")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);
}
