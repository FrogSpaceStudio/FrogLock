namespace FrogLock.Core.Catalog;

public sealed record Credit(string Name, string? Role);

public sealed record CreditGroup(string Name, IReadOnlyList<Credit> Credits);

public sealed record ProviderAuthor(string Name, Uri? Avatar);

public sealed record ModChange(string Category, string Text);

public sealed record ModUpdate(string Title, string? Version, DateTimeOffset? Added, IReadOnlyList<ModChange> Changes);

public sealed record ModProfile(
    CatalogItem Item,
    string DescriptionHtml,
    string LicenseHtml,
    IReadOnlyList<CreditGroup> Credits,
    ModRelease Release,
    bool HasUpdates,
    int UpdatesCount,
    bool IsObsolete,
    CatalogFreshness Freshness)
{
    public IReadOnlyList<DeclaredRequirement> Requirements { get; init; } = [];

    public ProviderAuthor? Submitter { get; init; }

    public CatalogCategory? Parent { get; init; }

    public IReadOnlyList<CatalogImage> Gallery { get; init; } = [];

    public IReadOnlyList<YouTubeVideo> Videos { get => field ?? []; init; } = [];

    public const int MaxVideos = 5;

    public const int MaxGallery = 20;

    public IReadOnlyList<CatalogImage> Images => Gallery.Count > 0 ? Gallery
        : Item.Image is { } image ? [new CatalogImage(image, Item.Sizes)]
        : [];
}

public sealed record DeclaredRequirement(string Name, ProviderItemId? Item);

public sealed record ModDetail(ModProfile Profile, ModDescription Description, ModDescription License);
