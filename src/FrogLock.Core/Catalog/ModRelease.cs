using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FrogLock.Core.Catalog;

public sealed record DownloadableFile(
    ProviderFileId Id,
    string Name,
    long Size,
    DateTimeOffset? Added,
    string? Md5Hint,
    string? ProviderAnalysis,
    string? ProviderAntivirus)
{
    public bool IsRar => Name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);

    public long? Downloads { get; init; }

    public string? Description { get; init; }
}

public sealed record ModRelease
{
    public ModRelease(ProviderItemId item, string? version, IReadOnlyList<DownloadableFile> files)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(files);
        Item = item;
        Version = version;
        Files = files;
        OfferHash = HashOf(files);
    }

    public ProviderItemId Item { get; }

    public string? Version { get; }

    public IReadOnlyList<DownloadableFile> Files { get; }

    public string OfferHash { get; }

    public long TotalSize => Files.Sum(file => file.Size);

    private static string HashOf(IReadOnlyList<DownloadableFile> files)
    {
        var lines = new StringBuilder();
        foreach (var file in files.OrderBy(file => file.Id.Provider).ThenBy(file => file.Id.Id))
        {
            lines.Append(CultureInfo.InvariantCulture, $"{file.Id}:{file.Size}\n");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString())));
    }
}
