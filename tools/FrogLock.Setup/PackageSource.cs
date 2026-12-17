namespace FrogLock.Setup;

internal sealed class PackageSource : IDisposable
{
    public const string TempPrefix = "FrogLock.Setup-";

    private readonly EmbeddedPackage.Payload? _payload;
    private readonly string _temp;
    private string? _folder;
    private string? _unpacked;

    private PackageSource(string? folder, EmbeddedPackage.Payload? payload, string temp)
    {
        _folder = folder;
        _payload = payload;
        _temp = temp;
    }

    public bool NeedsUnpacking => _folder is null;

    public static PackageSource FromFolder(string folder) => new(folder, null, Path.GetTempPath());

    public static PackageSource FromPayload(EmbeddedPackage.Payload payload, string? temp = null) => new(null, payload, temp ?? Path.GetTempPath());

    public static PackageSource? Of(string executable, string folder) =>
        File.Exists(Path.Combine(folder, Checksums.FileName)) ? FromFolder(folder)
        : EmbeddedPackage.Find(executable) is { } payload ? FromPayload(payload)
        : null;

    public string Prepare(Action<int, int>? progress = null)
    {
        if (_folder is not null)
        {
            return _folder;
        }

        Dispose();
        var folder = Directory.CreateDirectory(Path.Combine(_temp, TempPrefix + Guid.NewGuid().ToString("N"))).FullName;
        _unpacked = folder;
        _folder = _payload!.Extract(folder, progress);
        return _folder;
    }

    public void Dispose()
    {
        if (_unpacked is null)
        {
            return;
        }

        try
        {
            Directory.Delete(_unpacked, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
