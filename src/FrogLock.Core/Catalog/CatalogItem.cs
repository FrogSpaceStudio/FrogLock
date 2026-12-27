namespace FrogLock.Core.Catalog;

public sealed record CatalogCategory(long Id, string Name, long? ParentId = null, Uri? Icon = null);

public enum ContentRating
{
    Unrated,

    Adult,
}

public sealed record ProviderMetrics(long? Downloads, long? Likes, long? Views)
{
    public static ProviderMetrics None { get; } = new(null, null, null);
}

public sealed record CatalogItem(
    ProviderItemId Id,
    string Name,
    string? Author,
    CatalogCategory? Category,
    DateTimeOffset? Added,
    DateTimeOffset? Updated,
    ProviderMetrics Metrics,
    ContentRating Rating,
    bool HasFiles,
    Uri? Origin,
    Uri? Image = null,
    CatalogCategory? Root = null,
    ImageSizes? Sizes = null,
    bool IsObsolete = false)
{
    public WorkProgress? Work { get; init; }

    public int? ItemCount { get; init; }

    public Uri? Audio { get; init; }

    public Uri? ImageFor(double pixelWidth) => Sizes switch
    {
        { Width220: { } small } when pixelWidth <= 220 => small,
        { Width530: { } medium } when pixelWidth <= 530 => medium,
        _ => Image,
    };

    public Uri? QuickImage => Sizes?.Width530 ?? Sizes?.Width220 ?? Image;
}

public enum WorkStage
{
    Unknown,
    InDevelopment,
    OnHold,
    Completed,
}

public sealed record WorkProgress(WorkStage Stage, int? Percent);

public sealed record ImageSizes(Uri? Width220, Uri? Width530);

public sealed record CatalogImage(Uri Image, ImageSizes? Sizes = null)
{
    public Uri QuickImage => Sizes?.Width530 ?? Sizes?.Width220 ?? Image;

    public Uri SmallImage => Sizes?.Width220 ?? Sizes?.Width530 ?? Image;
}
