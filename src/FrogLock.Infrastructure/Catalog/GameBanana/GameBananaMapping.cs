using System.Globalization;
using System.Text.Json;
using FrogLock.Core.Catalog;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal static class GameBananaMapping
{
    private static readonly string[] _originHosts = ["gamebanana.com"];

    private const long MaxUnixSeconds = 253_402_300_799;

    private const int MaxDetailLength = 80;

    public static CatalogPage Page(GbIndex index, CatalogQuery query, DateTimeOffset now, ICollection<string> discarded)
    {
        var listing = Listing(index, query.Section, query.Page, query.PerPage, now, discarded);
        return new CatalogPage(query, listing.Items, listing.TotalCount, listing.IsLastPage, new CatalogFreshness(now)) { PageSize = query.PerPage, Discarded = listing.Discarded };
    }

    public static ProviderListing Listing(GbIndex index, CatalogSection section, int page, int perPage, DateTimeOffset requestedAt, ICollection<string> discarded)
    {
        var endpoint = section + "/Index";
        ThrowIfError(index.ErrorCode, endpoint);
        var metadata = index.Metadata ?? throw Invalid(endpoint, "falta _aMetadata");
        var records = index.Records ?? throw Invalid(endpoint, "falta _aRecords");
        if (metadata.RecordCount is not ({ } total and >= 0))
        {
            throw Invalid(endpoint, "_aMetadata._nRecordCount falta o es negativo");
        }

        if (records.Count > perPage)
        {
            throw Invalid(endpoint, string.Create(CultureInfo.InvariantCulture, $"la página trae {records.Count} registros y se pidieron {perPage}"));
        }

        var items = new List<CatalogItem>(records.Count);
        for (var position = 0; position < records.Count; position++)
        {
            var record = records[position];
            var where = string.Create(CultureInfo.InvariantCulture, $"{endpoint}, _aRecords[{position}]");
            if (Refusal(record) is { } refusal)
            {
                discarded.Add($"{where}: {refusal}");
                continue;
            }

            items.Add(Item(record, section, record.SubCategory ?? record.RootCategory, record.SubCategory is null ? null : record.RootCategory));
        }

        var isLast = records.Count == 0 || (metadata.IsComplete ?? (page * perPage >= total));
        return new ProviderListing(items, total, metadata.PerPage is > 0 and <= ProviderListing.MaxPerPage ? metadata.PerPage.Value : perPage, isLast,
            records.Count - items.Count, requestedAt);
    }

    public static CatalogPage CollectionPage(GbIndex index, CatalogQuery query, DateTimeOffset now, ICollection<string> discarded)
    {
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"Collection/{query.Collection}/Items");
        ThrowIfError(index.ErrorCode, endpoint);
        var metadata = index.Metadata ?? throw Invalid(endpoint, "falta _aMetadata");
        var records = index.Records ?? throw Invalid(endpoint, "falta _aRecords");
        if (metadata.RecordCount is not ({ } total and >= 0))
        {
            throw Invalid(endpoint, "_aMetadata._nRecordCount falta o es negativo");
        }

        var perPage = metadata.PerPage is > 0 and <= ProviderListing.MaxPerPage ? metadata.PerPage.Value : CollectionPageSize;
        if (records.Count > perPage)
        {
            throw Invalid(endpoint, string.Create(CultureInfo.InvariantCulture, $"la página trae {records.Count} registros y dice {perPage}"));
        }

        var items = new List<CatalogItem>(records.Count);
        var omitted = 0;
        var refused = 0;
        for (var position = 0; position < records.Count; position++)
        {
            var record = records[position];
            if (record.Game?.Id != GameBananaClient.DeadlockGameId || SectionOf(record.ModelName) is not { } section)
            {
                omitted++;
            }
            else if (Refusal(record) is { } refusal)
            {
                discarded.Add(string.Create(CultureInfo.InvariantCulture, $"{endpoint}, _aRecords[{position}]: {refusal}"));
                refused++;
            }
            else
            {
                items.Add(Item(record, section, record.SubCategory ?? record.RootCategory, record.SubCategory is null ? null : record.RootCategory));
            }
        }

        return new CatalogPage(query, items, total, records.Count == 0 || (metadata.IsComplete ?? (query.Page * perPage >= total)), new CatalogFreshness(now))
        {
            PageSize = perPage,
            Omitted = omitted,
            Discarded = refused,
        };
    }

    private const int CollectionPageSize = 15;

    private static CatalogSection? SectionOf(string? model) => model switch
    {
        "Mod" => CatalogSection.Mod,
        "Sound" => CatalogSection.Sound,
        "Wip" => CatalogSection.Wip,
        _ => null,
    };

    public static IReadOnlyList<AuthorMatch> Authors(GbIndex index) =>
        [.. (index.Records ?? []).Where(row => row.Id is > 0).Select(row => new AuthorMatch(row.Id!.Value, ProviderText.Line(row.Name))).Where(author => author.Name.Length > 0)];

    public static IReadOnlyList<ProviderCategory> Categories(IReadOnlyList<GbCategoryRow> rows, long? parent) =>
        [.. rows.Select(row => (row.Id, Name: ProviderText.Line(row.Name), row.Children, Icon: Picture(row.IconUrl)))
            .Where(row => row.Id is > 0 && row.Name.Length > 0)
            .Select(row => new ProviderCategory(new CatalogCategory(row.Id!.Value, row.Name, parent, row.Icon), row.Children is >= 0 ? row.Children : null))];

    public static IReadOnlyList<ProviderItemStatus> Statuses(IReadOnlyList<GbStatus> rows) =>
        [.. rows.Where(row => row.Id is > 0).Select(row => new ProviderItemStatus(row.Id!.Value, row switch
        {
            { IsTrashed: true } => AvailabilityState.Retired,
            { IsWithheld: true } or { IsPrivate: true } => AvailabilityState.Unavailable,
            _ => AvailabilityState.Available,
        }))];

    public static IReadOnlyDictionary<long, CardFacts> CardFacts(IReadOnlyList<GbCardFacts> rows) =>
        rows.Where(row => row.Id is > 0)
            .GroupBy(row => row.Id!.Value)
            .ToDictionary(group => group.Key, group => Facts(group.First()));

    private static CardFacts Facts(GbCardFacts row) =>
        new(new ProviderMetrics(Count(row.DownloadCount), Count(row.LikeCount), Count(row.ViewCount)), Category(row.SuperCategory),
            Category(row.Category), Category(row.RootCategory));

    public static ModProfile Profile(GbProfile profile, ProviderItemId requested, DateTimeOffset now)
    {
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"{requested.Section}/{requested.Id}/ProfilePage");
        ThrowIfError(profile.ErrorCode, endpoint);
        if (profile.IsTrashed == true)
        {
            throw new CatalogUnavailableException(new CatalogFailure(CatalogFailureKind.Retired, $"{endpoint}: _bIsTrashed."));
        }

        if (profile.IsWithheld == true || profile.IsPrivate == true)
        {
            throw new CatalogUnavailableException(new CatalogFailure(CatalogFailureKind.NotFound, $"{endpoint}: retenida o privada."));
        }

        if (Refusal(profile) is { } refusal)
        {
            throw Invalid(endpoint, refusal);
        }

        var parent = Category(profile.SuperCategory);
        var item = Item(profile, requested.Section, profile.Category, parent is not null && CatalogTag.IsRoot(parent) ? profile.SuperCategory : null);
        if (parent is not null && item.Category is { } leaf && leaf.Id != parent.Id)
        {
            item = item with { Category = leaf with { ParentId = parent.Id } };
        }

        if (item.Id != requested)
        {
            throw Invalid(endpoint, string.Create(CultureInfo.InvariantCulture, $"la ficha es de {item.Id}, no de {requested}"));
        }

        var files = (profile.Files ?? []).Select((file, position) => File(file,
            string.Create(CultureInfo.InvariantCulture, $"{endpoint}, _aFiles[{position}]"))).ToList();
        var credits = (profile.Credits ?? [])
            .Select(group => new CreditGroup(
                ProviderText.Line(group.GroupName),
                [.. (group.Authors ?? [])
                    .Select(author => new Credit(ProviderText.Line(author.Name), NullIfEmpty(ProviderText.Line(author.Role))))
                    .Where(credit => credit.Name.Length > 0)]))
            .Where(group => group.Credits.Count > 0)
            .ToList();
        var updates = Math.Max(profile.UpdatesCount ?? 0, 0);
        return new ModProfile(
            item with { HasFiles = files.Count > 0 },
            profile.Text ?? "",
            profile.License ?? "",
            credits,
            new ModRelease(item.Id, NullIfEmpty(ProviderText.Line(profile.Version, 40)), files),
            profile.HasUpdates ?? updates > 0,
            updates,
            profile.IsObsolete ?? false,
            new CatalogFreshness(now))
        {
            Requirements = Requirements(profile.Requirements),
            Submitter = ProviderText.Line(profile.Submitter?.Name) is { Length: > 0 } name
                ? new ProviderAuthor(name, Picture(profile.Submitter?.AvatarUrl))
                : null,
            Parent = parent,
            Gallery = Gallery(profile.PreviewMedia),
            Videos = Videos(profile.EmbeddedMedia),
        };
    }

    public static IReadOnlyList<ModUpdate> Updates(GbUpdates page, string endpoint, int limit)
    {
        ThrowIfError(page.ErrorCode, endpoint);
        return [.. (page.Records ?? [])
            .Select(record => new ModUpdate(
                ProviderText.Line(record.Name, 120),
                NullIfEmpty(ProviderText.Line(record.Version, 40)),
                Date(record.DateAdded),
                [.. (record.ChangeLog ?? [])
                    .Select(change => new ModChange(ProviderText.Line(change.Category, 40), ProviderText.Line(change.Text, 300)))
                    .Where(change => change.Text.Length > 0)
                    .Take(20)]))
            .Where(update => update.Title.Length > 0 || update.Changes.Count > 0)
            .Take(limit)];
    }

    private static List<DeclaredRequirement> Requirements(System.Text.Json.JsonElement? declared)
    {
        if (declared is not { ValueKind: System.Text.Json.JsonValueKind.Array } list)
        {
            return [];
        }

        return [.. list.EnumerateArray()
            .Where(pair => pair.ValueKind == System.Text.Json.JsonValueKind.Array && pair.GetArrayLength() >= 1
                && pair[0].ValueKind == System.Text.Json.JsonValueKind.String)
            .Select(pair => new DeclaredRequirement(
                ProviderText.Line(pair[0].GetString()),
                pair.GetArrayLength() >= 2 && pair[1].ValueKind == System.Text.Json.JsonValueKind.String ? ItemOf(pair[1].GetString()) : null))
            .Where(requirement => requirement.Name.Length > 0)
            .Take(20)];
    }

    private static ProviderItemId? ItemOf(string? url) =>
        Origin(url) is { } uri && uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is [var kind, var number]
            && long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? kind switch
            {
                "mods" => new ProviderItemId(CatalogProvider.GameBanana, CatalogSection.Mod, id),
                "sounds" => new ProviderItemId(CatalogProvider.GameBanana, CatalogSection.Sound, id),
                _ => null,
            }
            : null;

    public static ResolvedDownload Download(GbDownloadPage page, ProviderItemId item, ProviderFileId file, IReadOnlyCollection<string> downloadHosts)
    {
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"{item.Section}/{item.Id}/DownloadPage");
        ThrowIfError(page.ErrorCode, endpoint);
        var files = page.Files ?? throw Invalid(endpoint, "falta _aFiles");
        var position = files.ToList().FindIndex(candidate => candidate.Id == file.Id);
        if (position < 0)
        {
            throw new CatalogUnavailableException(new CatalogFailure(CatalogFailureKind.FileWithdrawn,
                string.Create(CultureInfo.InvariantCulture, $"{endpoint}: el archivo {file.Id} ya no está en la oferta.")));
        }

        var where = string.Create(CultureInfo.InvariantCulture, $"{endpoint}, _aFiles[{position}]");
        var offered = File(files[position], where);
        var url = DescriptionSanitizer.SafeLink(files[position].DownloadUrl);
        if (url is null || !url.IsDefaultPort || !downloadHosts.Contains(url.IdnHost, StringComparer.Ordinal)
            || url.AbsolutePath != string.Create(CultureInfo.InvariantCulture, $"/dl/{file.Id}") || url.Query.Length > 0)
        {
            throw Invalid(where, "_sDownloadUrl falta o no es el enlace /dl/ de ese archivo en un host de la lista de GameBanana");
        }

        return new ResolvedDownload(url, offered.Size, offered.Md5Hint);
    }

    private static string? Refusal(GbRecord record) =>
        record.Id is not > 0 ? "_idRow falta o no es positivo"
        : ProviderText.Line(record.Name).Length == 0 ? "_sName falta o está vacío"
        : null;

    private static CatalogItem Item(GbRecord record, CatalogSection section, GbCategory? category, GbCategory? root)
    {
        var leaf = Category(category);
        var rootCategory = Category(root);
        var small = Image(record.PreviewMedia, image => image.File220);
        var medium = Image(record.PreviewMedia, image => image.File530);
        return new CatalogItem(
            new ProviderItemId(CatalogProvider.GameBanana, section, record.Id!.Value),
            ProviderText.Line(record.Name),
            NullIfEmpty(ProviderText.Line(record.Submitter?.Name)),
            leaf,
            Date(record.DateAdded),
            Date(record.DateModified),
            new ProviderMetrics(Count(record.DownloadCount), Count(record.LikeCount), Count(record.ViewCount)),
            record.InitialVisibility is { } visibility && !visibility.Equals("show", StringComparison.OrdinalIgnoreCase)
                ? ContentRating.Adult
                : ContentRating.Unrated,
            record.HasFiles ?? true,
            Origin(record.ProfileUrl),
            Image(record.PreviewMedia, image => image.File),
            rootCategory is not null && rootCategory.Id != leaf?.Id ? rootCategory : null,
            small is null && medium is null ? null : new ImageSizes(small, medium),
            record.IsObsolete ?? false)
        {
            Work = section == CatalogSection.Wip ? Work(record) : null,
            ItemCount = section == CatalogSection.Collection && record.ItemCount is >= 0 ? record.ItemCount : null,
            Audio = section == CatalogSection.Sound ? Audio(record.PreviewMedia) : null,
        };
    }

    private static WorkProgress Work(GbRecord record) => new(
        record.DevelopmentState switch
        {
            "indev" => WorkStage.InDevelopment,
            "onhold" => WorkStage.OnHold,
            "comp" => WorkStage.Completed,
            _ => WorkStage.Unknown,
        },
        record.CompletionPercentage is >= 0 and <= 100 ? record.CompletionPercentage : null);

    private static CatalogCategory? Category(GbCategory? category)
    {
        var name = ProviderText.Line(category?.Name);
        var id = category?.Id is > 0 ? category.Id
            : Origin(category?.ProfileUrl) is { } uri && uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is ["mods" or "sounds" or "wips", "cats", var number]
                && long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed
            : null;
        return id is { } known && name.Length > 0 ? new CatalogCategory(known, name, Icon: Picture(category?.IconUrl)) : null;
    }

    private static Uri? Picture(string? url) =>
        DescriptionSanitizer.SafeLink(url) is { } uri && uri.IsDefaultPort && ImageHosts.Contains(uri.IdnHost, StringComparer.Ordinal)
            && !uri.AbsolutePath.Contains("/static/img/defaults/", StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;

    private static Uri? Image(GbPreviewMedia? media, Func<GbImage, string?> file) =>
        Screenshots(media).FirstOrDefault() is { } first ? Link(first, file) : null;

    private static IReadOnlyList<CatalogImage> Gallery(GbPreviewMedia? media) =>
        [.. Screenshots(media)
            .Select(image => Link(image, shot => shot.File) is { } original
                ? new CatalogImage(original, Link(image, shot => shot.File220) is var small && Link(image, shot => shot.File530) is var medium
                    && (small is not null || medium is not null) ? new ImageSizes(small, medium) : null)
                : null)
            .OfType<CatalogImage>()
            .Take(ModProfile.MaxGallery)];

    private static IReadOnlyList<YouTubeVideo> Videos(JsonElement? media) => media is not { ValueKind: JsonValueKind.Array } links ? [] :
        [.. links.EnumerateArray()
            .Where(link => link.ValueKind == JsonValueKind.String)
            .Select(link => YouTubeVideo.Of(link.GetString()))
            .OfType<YouTubeVideo>()
            .Distinct()
            .Take(ModProfile.MaxVideos)];

    private static IEnumerable<GbImage> Screenshots(GbPreviewMedia? media) =>
        (media?.Images ?? []).Where(image => (image.Type is null or "screenshot") && !string.IsNullOrEmpty(image.BaseUrl) && !string.IsNullOrEmpty(image.File));

    private static Uri? Link(GbImage image, Func<GbImage, string?> file) =>
        file(image) is { Length: > 0 } name && !name.Contains('/', StringComparison.Ordinal) && !name.Contains('\\', StringComparison.Ordinal)
            && DescriptionSanitizer.SafeLink(image.BaseUrl!.TrimEnd('/') + "/" + Uri.EscapeDataString(name)) is { } uri
            && uri.IsDefaultPort && ImageHosts.Contains(uri.IdnHost, StringComparer.Ordinal)
                ? uri
                : null;

    private static Uri? Audio(GbPreviewMedia? media) =>
        DescriptionSanitizer.SafeLink(media?.Metadata?.AudioUrl) is { } uri && GameBananaSounds.Accepts(uri) ? uri : null;

    public static IReadOnlyList<string> ImageHosts { get; } = ["images.gamebanana.com"];

    private static DownloadableFile File(GbFile file, string where)
    {
        if (file.Id is not ({ } id and > 0))
        {
            throw Invalid(where, "_idRow falta o no es positivo");
        }

        var name = ProviderText.Line(file.File);
        if (name.Length == 0)
        {
            throw Invalid(where, "_sFile falta o está vacío");
        }

        if (file.Size is not ({ } size and >= 0))
        {
            throw Invalid(where, "_nFilesize falta o es negativo");
        }

        var md5 = file.Md5?.Trim().ToLowerInvariant();
        return new DownloadableFile(
            new ProviderFileId(CatalogProvider.GameBanana, id),
            name,
            size,
            Date(file.DateAdded),
            md5 is { Length: 32 } && md5.All(char.IsAsciiHexDigitLower) ? md5 : null,
            NullIfEmpty(ProviderText.Line(file.AnalysisResult, MaxDetailLength)),
            NullIfEmpty(ProviderText.Line(file.AvResult, MaxDetailLength)))
        {
            Downloads = Count(file.DownloadCount),
            Description = NullIfEmpty(ProviderText.Line(file.Description, MaxDetailLength)),
        };
    }

    public static Dictionary<long, ModRelease> Releases(IReadOnlyList<GbRelease> rows, CatalogSection section, string endpoint)
    {
        var releases = new Dictionary<long, ModRelease>();
        foreach (var row in rows)
        {
            if (row.Id is not ({ } id and > 0))
            {
                continue;
            }

            try
            {
                var files = (row.Files ?? []).Select((file, position) => File(file,
                    string.Create(CultureInfo.InvariantCulture, $"{endpoint}, {id}, _aFiles[{position}]"))).ToList();
                releases[id] = new ModRelease(new ProviderItemId(CatalogProvider.GameBanana, section, id), NullIfEmpty(ProviderText.Line(row.Version, 40)), files);
            }
            catch (CatalogUnavailableException)
            {
            }
        }

        return releases;
    }

    private static DateTimeOffset? Date(long? unixSeconds) =>
        unixSeconds is > 0 and <= MaxUnixSeconds ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds.Value) : null;

    private static long? Count(long? value) => value is >= 0 ? value : null;

    private static Uri? Origin(string? url) =>
        DescriptionSanitizer.SafeLink(url) is { } uri && _originHosts.Contains(uri.IdnHost, StringComparer.Ordinal) && uri.IsDefaultPort ? uri : null;

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    public static void ThrowIfError(string? errorCode, string endpoint)
    {
        if (errorCode == "NO_SUCH_RECORD")
        {
            throw new CatalogUnavailableException(new CatalogFailure(CatalogFailureKind.NotFound, $"{endpoint}: _sErrorCode=NO_SUCH_RECORD."));
        }

        if (errorCode is not null)
        {
            throw Invalid(endpoint, "_sErrorCode=" + ProviderText.Line(errorCode, MaxDetailLength));
        }
    }

    public static CatalogUnavailableException Invalid(string endpoint, string detail, Exception? inner = null) =>
        new(new CatalogFailure(CatalogFailureKind.InvalidResponse, $"{endpoint}: {detail}."), inner);
}
