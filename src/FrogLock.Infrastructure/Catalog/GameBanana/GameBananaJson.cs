using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal sealed class GbIndex
{
    [JsonPropertyName("_sErrorCode")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("_aMetadata")]
    public GbMetadata? Metadata { get; init; }

    [JsonPropertyName("_aRecords")]
    public IReadOnlyList<GbRecord>? Records { get; init; }
}

internal sealed class GbMetadata
{
    [JsonPropertyName("_nRecordCount")]
    public int? RecordCount { get; init; }

    [JsonPropertyName("_nPerpage")]
    public int? PerPage { get; init; }

    [JsonPropertyName("_bIsComplete")]
    public bool? IsComplete { get; init; }
}

internal class GbRecord
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sProfileUrl")]
    public string? ProfileUrl { get; init; }

    [JsonPropertyName("_tsDateAdded")]
    public long? DateAdded { get; init; }

    [JsonPropertyName("_tsDateModified")]
    public long? DateModified { get; init; }

    [JsonPropertyName("_bHasFiles")]
    public bool? HasFiles { get; init; }

    [JsonPropertyName("_aSubmitter")]
    public GbMember? Submitter { get; init; }

    [JsonPropertyName("_aRootCategory")]
    public GbCategory? RootCategory { get; init; }

    [JsonPropertyName("_aSubCategory")]
    public GbCategory? SubCategory { get; init; }

    [JsonPropertyName("_sInitialVisibility")]
    public string? InitialVisibility { get; init; }

    [JsonPropertyName("_nLikeCount")]
    public long? LikeCount { get; init; }

    [JsonPropertyName("_nViewCount")]
    public long? ViewCount { get; init; }

    [JsonPropertyName("_bIsObsolete")]
    public bool? IsObsolete { get; init; }

    [JsonPropertyName("_nDownloadCount")]
    public long? DownloadCount { get; init; }

    [JsonPropertyName("_sModelName")]
    public string? ModelName { get; init; }

    [JsonPropertyName("_aGame")]
    public GbGame? Game { get; init; }

    [JsonPropertyName("_akDevelopmentState")]
    public string? DevelopmentState { get; init; }

    [JsonPropertyName("_iCompletionPercentage")]
    public int? CompletionPercentage { get; init; }

    [JsonPropertyName("_nItemCount")]
    public int? ItemCount { get; init; }

    [JsonPropertyName("_aPreviewMedia")]
    public GbPreviewMedia? PreviewMedia { get; init; }
}

internal sealed class GbGame
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }
}

internal sealed class GbPreviewMedia
{
    [JsonPropertyName("_aImages")]
    public IReadOnlyList<GbImage>? Images { get; init; }

    [JsonPropertyName("_aMetadata")]
    public GbPreviewMetadata? Metadata { get; init; }
}

internal sealed class GbPreviewMetadata
{
    [JsonPropertyName("_sAudioUrl")]
    public string? AudioUrl { get; init; }
}

internal sealed class GbImage
{
    [JsonPropertyName("_sType")]
    public string? Type { get; init; }

    [JsonPropertyName("_sBaseUrl")]
    public string? BaseUrl { get; init; }

    [JsonPropertyName("_sFile")]
    public string? File { get; init; }

    [JsonPropertyName("_sFile220")]
    public string? File220 { get; init; }

    [JsonPropertyName("_sFile530")]
    public string? File530 { get; init; }
}

internal sealed class GbProfile : GbRecord
{
    [JsonPropertyName("_aEmbeddedMedia")]
    public JsonElement? EmbeddedMedia { get; init; }

    [JsonPropertyName("_sErrorCode")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("_sText")]
    public string? Text { get; init; }

    [JsonPropertyName("_sVersion")]
    public string? Version { get; init; }

    [JsonPropertyName("_bHasUpdates")]
    public bool? HasUpdates { get; init; }

    [JsonPropertyName("_nUpdatesCount")]
    public int? UpdatesCount { get; init; }

    [JsonPropertyName("_aCredits")]
    public IReadOnlyList<GbCreditGroup>? Credits { get; init; }

    [JsonPropertyName("_sLicense")]
    public string? License { get; init; }

    [JsonPropertyName("_aRequirements")]
    public System.Text.Json.JsonElement? Requirements { get; init; }

    [JsonPropertyName("_aCategory")]
    public GbCategory? Category { get; init; }

    [JsonPropertyName("_aSuperCategory")]
    public GbCategory? SuperCategory { get; init; }

    [JsonPropertyName("_bIsTrashed")]
    public bool? IsTrashed { get; init; }

    [JsonPropertyName("_bIsWithheld")]
    public bool? IsWithheld { get; init; }

    [JsonPropertyName("_bIsPrivate")]
    public bool? IsPrivate { get; init; }

    [JsonPropertyName("_aFiles")]
    public IReadOnlyList<GbFile>? Files { get; init; }
}

internal sealed class GbMember
{
    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sAvatarUrl")]
    public string? AvatarUrl { get; init; }
}

internal sealed class GbCategory
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sProfileUrl")]
    public string? ProfileUrl { get; init; }

    [JsonPropertyName("_sIconUrl")]
    public string? IconUrl { get; init; }
}

internal sealed class GbError
{
    [JsonPropertyName("_sErrorCode")]
    public string? ErrorCode { get; init; }
}

internal sealed class GbCategoryRow
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_nCategoryCount")]
    public int? Children { get; init; }

    [JsonPropertyName("_sIconUrl")]
    public string? IconUrl { get; init; }
}

internal sealed class GbStatus
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_bIsTrashed")]
    public bool? IsTrashed { get; init; }

    [JsonPropertyName("_bIsWithheld")]
    public bool? IsWithheld { get; init; }

    [JsonPropertyName("_bIsPrivate")]
    public bool? IsPrivate { get; init; }
}

internal sealed class GbCardFacts
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_nDownloadCount")]
    public long? DownloadCount { get; init; }

    [JsonPropertyName("_nLikeCount")]
    public long? LikeCount { get; init; }

    [JsonPropertyName("_nViewCount")]
    public long? ViewCount { get; init; }

    [JsonPropertyName("_aSuperCategory")]
    public GbCategory? SuperCategory { get; init; }

    [JsonPropertyName("_aCategory")]
    public GbCategory? Category { get; init; }

    [JsonPropertyName("_aRootCategory")]
    public GbCategory? RootCategory { get; init; }
}

internal sealed class GbUpdates
{
    [JsonPropertyName("_sErrorCode")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("_aRecords")]
    public IReadOnlyList<GbUpdate>? Records { get; init; }
}

internal sealed class GbUpdate
{
    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sVersion")]
    public string? Version { get; init; }

    [JsonPropertyName("_tsDateAdded")]
    public long? DateAdded { get; init; }

    [JsonPropertyName("_aChangeLog")]
    public IReadOnlyList<GbChange>? ChangeLog { get; init; }
}

internal sealed class GbChange
{
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("cat")]
    public string? Category { get; init; }
}

internal sealed class GbCreditGroup
{
    [JsonPropertyName("_sGroupName")]
    public string? GroupName { get; init; }

    [JsonPropertyName("_aAuthors")]
    public IReadOnlyList<GbCreditAuthor>? Authors { get; init; }
}

internal sealed class GbCreditAuthor
{
    [JsonPropertyName("_sName")]
    public string? Name { get; init; }

    [JsonPropertyName("_sRole")]
    public string? Role { get; init; }
}

internal sealed class GbFile
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_sFile")]
    public string? File { get; init; }

    [JsonPropertyName("_nFilesize")]
    public long? Size { get; init; }

    [JsonPropertyName("_tsDateAdded")]
    public long? DateAdded { get; init; }

    [JsonPropertyName("_sMd5Checksum")]
    public string? Md5 { get; init; }

    [JsonPropertyName("_sAnalysisResult")]
    public string? AnalysisResult { get; init; }

    [JsonPropertyName("_sAvResult")]
    public string? AvResult { get; init; }

    [JsonPropertyName("_sDownloadUrl")]
    public string? DownloadUrl { get; init; }

    [JsonPropertyName("_nDownloadCount")]
    public long? DownloadCount { get; init; }

    [JsonPropertyName("_sDescription")]
    public string? Description { get; init; }
}

internal sealed class GbRelease
{
    [JsonPropertyName("_idRow")]
    public long? Id { get; init; }

    [JsonPropertyName("_sVersion")]
    public string? Version { get; init; }

    [JsonPropertyName("_aFiles")]
    public IReadOnlyList<GbFile>? Files { get; init; }
}

internal sealed class GbDownloadPage
{
    [JsonPropertyName("_sErrorCode")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("_aFiles")]
    public IReadOnlyList<GbFile>? Files { get; init; }
}

[JsonSourceGenerationOptions(
    MaxDepth = GameBananaJsonContext.MaxDepth,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Disallow,
    AllowTrailingCommas = false,
    NumberHandling = JsonNumberHandling.Strict)]
[JsonSerializable(typeof(GbIndex))]
[JsonSerializable(typeof(GbProfile))]
[JsonSerializable(typeof(GbDownloadPage))]
[JsonSerializable(typeof(GbError))]
[JsonSerializable(typeof(List<GbCategoryRow>))]
[JsonSerializable(typeof(List<GbStatus>))]
[JsonSerializable(typeof(List<GbCardFacts>))]
[JsonSerializable(typeof(List<GbRelease>))]
[JsonSerializable(typeof(GbUpdates))]
internal sealed partial class GameBananaJsonContext : JsonSerializerContext
{
    public const int MaxDepth = 16;
}
