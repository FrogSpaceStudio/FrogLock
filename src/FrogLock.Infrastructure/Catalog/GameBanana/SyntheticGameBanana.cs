using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal sealed class SyntheticGameBanana(string directory, long bytesPerSecond = 0) : HttpMessageHandler
{
    public const string IndexFile = "mod-index.json";

    private const int MaxFileBytes = 2 << 20;

    private const int MaxIndexBytes = 64 << 20;

    private static readonly JsonDocumentOptions _reading = new() { MaxDepth = GameBananaJsonContext.MaxDepth };

    private static readonly DateTimeOffset _published = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly ConcurrentDictionary<long, (string Md5, long Size)> _archives = new();
    private readonly ConcurrentDictionary<string, byte[]> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<JsonObject>> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<JsonObject>> _categories = new(StringComparer.Ordinal);
    private Dictionary<long, SyntheticFile>? _files;

    private readonly Lock _gate = new();
    private long _requests;
    private long _bytes;

    public string Directory { get; } = Path.GetFullPath(directory);

    public TimeSpan Latency { get; set; }

    public long Requests => Interlocked.Read(ref _requests);

    public long Bytes => Interlocked.Read(ref _bytes);

    public static bool IsFixtureFolder(string directory) => File.Exists(Path.Combine(directory, IndexFile));

    public void Add(string section, JsonObject record)
    {
        lock (_gate)
        {
            Records(section).Add(record);
        }
    }

    public void Remove(string section, long id)
    {
        lock (_gate)
        {
            Records(section).RemoveAll(record => (long?)record["_idRow"] == id);
        }
    }

    public void Set(string section, long id, string field, JsonNode? value)
    {
        lock (_gate)
        {
            foreach (var record in Records(section).Where(record => (long?)record["_idRow"] == id))
            {
                record[field] = value?.DeepClone();
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var uri = request.RequestUri!;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments is ["preview", "sounds", _] && GameBananaSounds.Accepts(uri))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(SyntheticSound.Bytes), RequestMessage = request };
        }

        if (GameBananaMapping.ImageHosts.Contains(uri.IdnHost, StringComparer.Ordinal))
        {
            return segments switch
            {
                ["img", "ss", "mods" or "wips", var image] => Image(request, image),
                ["img", "ico", "ModCategory", var icon] => Image(request, icon),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request },
            };
        }

        if (segments is ["dl", var fileText] && long.TryParse(fileText, NumberStyles.None, CultureInfo.InvariantCulture, out var fileId)
            && Files().TryGetValue(fileId, out var file))
        {
            return Download(request, fileId, file);
        }

        if (Latency > TimeSpan.Zero)
        {
            await Task.Delay(Latency, cancellationToken);
        }

        var query = Query(uri);
        var (status, body) = segments switch
        {
            ["apiv11", "Util", "Search", "Results"] when query.GetValueOrDefault("_sModelName") == "Member" => Serialized(() => Members(query)),
            ["apiv11", "Mod" or "Sound" or "Wip" or "Collection", "Index"] => Serialized(() => Index(segments[1], query)),
            ["apiv11", "Mod" or "Sound" or "Wip" or "Collection", "Categories"] => Serialized(() => Categories(segments[1], query)),
            ["apiv11", "Mod" or "Sound" or "Wip" or "Collection", "Multi"] => Serialized(() => Multi(segments[1], query)),
            ["apiv11", "Mod" or "Sound" or "Wip" or "Collection", var id, "ProfilePage" or "DownloadPage"]
                when long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) =>
                await ProfileAsync(segments[1], number, download: segments[3] == "DownloadPage", cancellationToken),
            ["apiv11", "Mod" or "Sound" or "Wip" or "Collection", var updated, "Updates"]
                when long.TryParse(updated, NumberStyles.None, CultureInfo.InvariantCulture, out var number) => Updates(segments[1], number),
            ["apiv11", "Collection", var opened, "Items"]
                when long.TryParse(opened, NumberStyles.None, CultureInfo.InvariantCulture, out var number) => Serialized(() => CollectionItems(number, query)),
            _ => (HttpStatusCode.OK, """{"_sErrorCode":"NO_SUCH_ROUTE"}"""u8.ToArray()),
        };
        Interlocked.Increment(ref _requests);
        Interlocked.Add(ref _bytes, body.Length);
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return new HttpResponseMessage(status) { Content = content, RequestMessage = request };
    }

    private HttpResponseMessage Download(HttpRequestMessage request, long fileId, SyntheticFile file)
    {
        var bytes = file.Build();
        var etag = new EntityTagHeaderValue($"\"{Archive(fileId, file).Md5}\"");
        var from = request.Headers.Range is { Unit: "bytes", Ranges.Count: 1 } range && range.Ranges.First() is { From: { } start, To: null }
            && start > 0 && start < bytes.Length && (request.Headers.IfRange is null || request.Headers.IfRange.EntityTag?.Tag == etag.Tag)
            ? (int)start
            : 0;
        var body = new MemoryStream(bytes, from, bytes.Length - from, writable: false);
        var content = new StreamContent(bytesPerSecond > 0 ? new PacedStream(body, bytesPerSecond) : body);
        content.Headers.ContentLength = bytes.Length - from;
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        content.Headers.LastModified = _published;
        if (from > 0)
        {
            content.Headers.ContentRange = new ContentRangeHeaderValue(from, bytes.Length - 1, bytes.Length);
        }

        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = content, RequestMessage = request };
        response.Headers.ETag = etag;
        response.Headers.AcceptRanges.Add("bytes");
        return response;
    }

    private HttpResponseMessage Image(HttpRequestMessage request, string name)
    {
        var content = new ByteArrayContent(_images.GetOrAdd(name, SyntheticImage.Build));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Headers.LastModified = _published;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request };
    }

    private byte[] WithArchives(byte[] profile)
    {
        var node = JsonNode.Parse(profile, documentOptions: _reading);
        foreach (var file in node?["_aFiles"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            if (SyntheticFile.Read(file) is { } synthetic)
            {
                var archive = Archive(synthetic.Id, synthetic);
                file["_sMd5Checksum"] = archive.Md5;
                file["_nFilesize"] = archive.Size;
            }
        }

        return Encoding.UTF8.GetBytes(node?.ToJsonString() ?? "{}");
    }

    private (string Md5, long Size) Archive(long id, SyntheticFile file) => _archives.GetOrAdd(id, _ =>
    {
        var bytes = file.Build();
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(bytes);
        return (Convert.ToHexStringLower(md5.GetHashAndReset()), bytes.Length);
    });

    private (HttpStatusCode, byte[]) Updates(string section, long id)
    {
        var path = Path.Combine(Directory, string.Create(CultureInfo.InvariantCulture, $"{section.ToLowerInvariant()}-{id}-updates.json"));
        return File.Exists(path) && new FileInfo(path).Length <= MaxFileBytes
            ? (HttpStatusCode.OK, File.ReadAllBytes(path))
            : (HttpStatusCode.OK, """{"_aMetadata":{"_nRecordCount":0},"_aRecords":[]}"""u8.ToArray());
    }

    private Dictionary<long, SyntheticFile> Files()
    {
        if (_files is { } known)
        {
            return known;
        }

        var files = new Dictionary<long, SyntheticFile>();
        foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*-profile.json"))
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                continue;
            }

            foreach (var file in JsonNode.Parse(File.ReadAllBytes(path), documentOptions: _reading)?["_aFiles"]?.AsArray().OfType<JsonObject>() ?? [])
            {
                if (SyntheticFile.Read(file) is { } synthetic)
                {
                    files[synthetic.Id] = synthetic;
                }
            }
        }

        return _files = files;
    }

    private string PathOf(string section, long id) =>
        Path.Combine(Directory, string.Create(CultureInfo.InvariantCulture, $"{section.ToLowerInvariant()}-{id}-profile.json"));

    private (HttpStatusCode, byte[]) Serialized(Func<(HttpStatusCode, byte[])> respond)
    {
        lock (_gate)
        {
            return respond();
        }
    }

    private async Task<(HttpStatusCode, byte[])> ProfileAsync(string section, long id, bool download, CancellationToken cancellationToken)
    {
        byte[]? profile;
        JsonObject? record;
        JsonObject? parent;
        lock (_gate)
        {
            record = Records(section).FirstOrDefault(candidate => (long?)candidate["_idRow"] == id) is { } found ? (JsonObject)found.DeepClone() : null;
            parent = record is null ? null : SuperCategory(section, record);
        }

        var path = PathOf(section, id);
        var listed = File.Exists(Path.Combine(Directory, section.ToLowerInvariant() + "-index.json"));
        if (File.Exists(path) && (record is not null || !listed))
        {
            profile = WithArchives(await File.ReadAllBytesAsync(path, cancellationToken));
            if (record is not null)
            {
                var node = JsonNode.Parse(profile, documentOptions: _reading)!.AsObject();
                foreach (var flag in new[] { "_bIsTrashed", "_bIsWithheld", "_bIsPrivate" })
                {
                    if (record[flag] is { } value)
                    {
                        node[flag] = value.DeepClone();
                    }
                }

                profile = Encoding.UTF8.GetBytes(node.ToJsonString());
            }
        }
        else if (record is not null)
        {
            var leaf = record["_aSubCategory"] ?? record["_aRootCategory"];
            profile = Encoding.UTF8.GetBytes(new JsonObject
            {
                ["_idRow"] = id,
                ["_sName"] = record["_sName"]?.DeepClone(),
                ["_sProfileUrl"] = record["_sProfileUrl"]?.DeepClone(),
                ["_tsDateAdded"] = record["_tsDateAdded"]?.DeepClone(),
                ["_tsDateModified"] = record["_tsDateModified"]?.DeepClone(),
                ["_bHasFiles"] = false,
                ["_aPreviewMedia"] = record["_aPreviewMedia"]?.DeepClone(),
                ["_aSubmitter"] = record["_aSubmitter"]?.DeepClone(),
                ["_sInitialVisibility"] = record["_sInitialVisibility"]?.DeepClone(),
                ["_nLikeCount"] = record["_nLikeCount"]?.DeepClone(),
                ["_nViewCount"] = record["_nViewCount"]?.DeepClone(),
                ["_bIsTrashed"] = record["_bIsTrashed"]?.DeepClone() ?? false,
                ["_bIsWithheld"] = record["_bIsWithheld"]?.DeepClone() ?? false,
                ["_bIsPrivate"] = record["_bIsPrivate"]?.DeepClone(),
                ["_sText"] = "<p>Ficha sintética sin archivos: un registro del catálogo de ejemplo.</p>",
                ["_sVersion"] = "1.0",
                ["_aCategory"] = leaf is null ? null : new JsonObject
                {
                    ["_idRow"] = CategoryId(leaf),
                    ["_sName"] = leaf["_sName"]?.DeepClone(),
                    ["_sProfileUrl"] = leaf["_sProfileUrl"]?.DeepClone(),
                },
                ["_aSuperCategory"] = parent,
                ["_aFiles"] = new JsonArray(),
            }.ToJsonString());
        }
        else
        {
            return (HttpStatusCode.NotFound, """{"_sErrorCode":"NO_SUCH_RECORD"}"""u8.ToArray());
        }

        return (HttpStatusCode.OK, download ? DownloadPage(profile) : profile);
    }

    private List<JsonObject> Records(string section)
    {
        if (_records.TryGetValue(section, out var known))
        {
            return known;
        }

        var path = Path.Combine(Directory, section.ToLowerInvariant() + "-index.json");
        var records = !File.Exists(path) ? []
            : new FileInfo(path).Length > MaxIndexBytes ? throw new InvalidDataException($"{path} pasa de {MaxIndexBytes} bytes.")
            : (JsonNode.Parse(File.ReadAllBytes(path), documentOptions: _reading)?["_aRecords"]?.AsArray() ?? []).OfType<JsonObject>().ToList();
        _records[section] = records;
        return records;
    }

    private List<JsonObject> CategoryTree(string section)
    {
        if (_categories.TryGetValue(section, out var known))
        {
            return known;
        }

        var path = Path.Combine(Directory, section.ToLowerInvariant() + "-categories.json");
        var tree = File.Exists(path) && new FileInfo(path).Length <= MaxFileBytes
            ? (JsonNode.Parse(File.ReadAllBytes(path), documentOptions: _reading)?.AsArray() ?? []).OfType<JsonObject>().ToList()
            : [];
        _categories[section] = tree;
        return tree;
    }

    private static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .GroupBy(pair => Uri.UnescapeDataString(pair[0]), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Uri.UnescapeDataString(group.Last().ElementAtOrDefault(1) ?? ""), StringComparer.Ordinal);

    private static byte[] DownloadPage(byte[] profile) => Encoding.UTF8.GetBytes(new JsonObject
    {
        ["_aFiles"] = JsonNode.Parse(profile, documentOptions: _reading)?["_aFiles"]?.DeepClone() ?? new JsonArray(),
    }.ToJsonString());

    private static long? CategoryId(JsonNode? category) =>
        (long?)category?["_idRow"] is { } id ? id
        : ((string?)category?["_sProfileUrl"])?.Split("/cats/") is [_, var number]
            && long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
        : null;

    private static bool Hidden(JsonObject record) =>
        (bool?)record["_bIsTrashed"] == true || (bool?)record["_bIsWithheld"] == true || (bool?)record["_bIsPrivate"] == true;

    private static (HttpStatusCode, byte[]) Error(HttpStatusCode status, string code) =>
        (status, Encoding.UTF8.GetBytes(new JsonObject { ["_sErrorCode"] = code }.ToJsonString()));

    private static (HttpStatusCode, byte[]) InputError(string parameter, string code, string message) =>
        (HttpStatusCode.BadRequest, Encoding.UTF8.GetBytes(new JsonObject
        {
            ["_sErrorCode"] = "INPUT_ERRORS",
            ["_aErrorData"] = new JsonObject { [parameter] = new JsonObject { ["_sErrorCode"] = code, ["_sErrorMessage"] = message } },
        }.ToJsonString()));

    private (HttpStatusCode, byte[]) Index(string section, Dictionary<string, string> query)
    {
        var perPage = int.TryParse(query.GetValueOrDefault("_nPerpage"), CultureInfo.InvariantCulture, out var n) ? n : 15;
        if (perPage is < 1 or > 50)
        {
            return Error(HttpStatusCode.BadRequest, "INVALID_PERPAGE");
        }

        string? text = null;
        if (query.TryGetValue("_aFilters[Generic_Name]", out var name))
        {
            if (!name.StartsWith("contains,", StringComparison.Ordinal))
            {
                return Error(HttpStatusCode.BadRequest, "INVALID_FILTER_VALUE");
            }

            text = name["contains,".Length..];
        }

        HashSet<long>? categories = null;
        if (query.TryGetValue("_aFilters[Generic_Category]", out var category) && long.TryParse(category, NumberStyles.None, CultureInfo.InvariantCulture, out var root))
        {
            categories = Descendants(section, root);
        }

        long? submitter = query.TryGetValue("_aFilters[Generic_Submitter]", out var author) && long.TryParse(author, NumberStyles.None, CultureInfo.InvariantCulture, out var member)
            ? member
            : null;
        if (section == "Collection" && query.GetValueOrDefault("_sSort") is "Generic_MostDownloaded")
        {
            return InputError("_sSort", "UNKNOWN_SORT", "Sort alias not recognized");
        }

        var game = query.GetValueOrDefault("_aFilters[Generic_Game]") == GameBananaClient.DeadlockGameId.ToString(CultureInfo.InvariantCulture);
        var records = Records(section)
            .Where(record => game && !Hidden(record) && (submitter is null || (long?)record["_aSubmitter"]?["_idRow"] == submitter))
            .Where(record => text is null
                || CultureInfo.InvariantCulture.CompareInfo.IndexOf((string?)record["_sName"] ?? "", text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            .Where(record => categories is null
                || (CategoryId(record["_aRootCategory"]) is { } rootId && categories.Contains(rootId))
                || (CategoryId(record["_aSubCategory"]) is { } leafId && categories.Contains(leafId)));
        var sorted = query.GetValueOrDefault("_sSort") switch
        {
            "Generic_MostDownloaded" => records.OrderByDescending(record => (long?)record["_nDownloadCount"] ?? 0),
            "Generic_LatestModified" => records.OrderByDescending(record => (long?)record["_tsDateModified"] ?? 0),
            "Generic_MostLiked" => records.OrderByDescending(record => (long?)record["_nLikeCount"] ?? 0),
            _ => records.OrderByDescending(record => (long?)record["_tsDateAdded"] ?? 0),
        };
        var matching = sorted.ThenByDescending(record => (long?)record["_idRow"] ?? 0).ToList();
        var page = Math.Max(1, int.TryParse(query.GetValueOrDefault("_nPage"), CultureInfo.InvariantCulture, out var p) ? p : 1);
        var slice = matching.Skip((page - 1) * perPage).Take(perPage).Select(record => record.DeepClone()).ToArray();
        var response = new JsonObject
        {
            ["_aMetadata"] = new JsonObject
            {
                ["_nRecordCount"] = matching.Count,
                ["_nPerpage"] = perPage,
                ["_bIsComplete"] = page * perPage >= matching.Count,
            },
            ["_aRecords"] = new JsonArray(slice),
        };
        return (HttpStatusCode.OK, Encoding.UTF8.GetBytes(response.ToJsonString()));
    }

    private (HttpStatusCode, byte[]) Members(Dictionary<string, string> query)
    {
        var text = query.GetValueOrDefault("_sSearchString", "");
        var members = Records("Mod").Concat(Records("Sound")).Concat(Records("Wip")).Select(record => record["_aSubmitter"]).OfType<JsonObject>()
            .Where(one => one["_idRow"] is not null && ((string?)one["_sName"])?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)
            .DistinctBy(one => (long?)one["_idRow"])
            .Select(one => (JsonNode)new JsonObject { ["_idRow"] = (long?)one["_idRow"], ["_sName"] = (string?)one["_sName"], ["_sModelName"] = "Member" })
            .ToArray();
        return (HttpStatusCode.OK, Encoding.UTF8.GetBytes(new JsonObject
        {
            ["_aMetadata"] = new JsonObject { ["_nRecordCount"] = members.Length, ["_nPerpage"] = 15, ["_bIsComplete"] = true },
            ["_aRecords"] = new JsonArray(members),
        }.ToJsonString()));
    }

    private (HttpStatusCode, byte[]) CollectionItems(long id, Dictionary<string, string> query)
    {
        const int PerPage = 15;
        if (Records("Collection").FirstOrDefault(record => (long?)record["_idRow"] == id) is not { } collection)
        {
            return Error(HttpStatusCode.NotFound, "NO_SUCH_RECORD");
        }

        var names = collection["_aSyntheticItems"]?.AsArray().Select(name => (string?)name).OfType<string>().ToList() ?? [];
        var page = Math.Max(1, int.TryParse(query.GetValueOrDefault("_nPage"), CultureInfo.InvariantCulture, out var number) ? number : 1);
        var records = names.Skip((page - 1) * PerPage).Take(PerPage).Select(name =>
        {
            var parts = name.Split('/');
            var item = long.Parse(parts[1], CultureInfo.InvariantCulture);
            var record = Records(parts[0]).FirstOrDefault(candidate => (long?)candidate["_idRow"] == item) is { } found
                ? (JsonObject)found.DeepClone()
                : new JsonObject { ["_idRow"] = item, ["_sName"] = name };
            record["_sModelName"] = parts[0];
            record["_aGame"] = new JsonObject
            {
                ["_idRow"] = parts.Length > 2 ? long.Parse(parts[2], CultureInfo.InvariantCulture) : GameBananaClient.DeadlockGameId,
            };
            record.Remove("_aSubCategory");
            return (JsonNode)record;
        });
        return (HttpStatusCode.OK, Encoding.UTF8.GetBytes(new JsonObject
        {
            ["_aMetadata"] = new JsonObject { ["_nRecordCount"] = names.Count, ["_nPerpage"] = PerPage, ["_bIsComplete"] = page * PerPage >= names.Count },
            ["_aRecords"] = new JsonArray([.. records]),
        }.ToJsonString()));
    }

    private HashSet<long> Descendants(string section, long root)
    {
        var found = new HashSet<long> { root };
        var tree = CategoryTree(section);
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var node in tree)
            {
                if ((long?)node["_idParentCategoryRow"] is { } parent && found.Contains(parent) && (long?)node["_idRow"] is { } id && found.Add(id))
                {
                    grew = true;
                }
            }
        }

        return found;
    }

    private (HttpStatusCode, byte[]) Categories(string section, Dictionary<string, string> query)
    {
        var tree = CategoryTree(section);
        long? parent = query.TryGetValue("_idCategoryRow", out var text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        if (parent is null && !query.ContainsKey("_idGameRow"))
        {
            return Error(HttpStatusCode.BadRequest, "INPUT_ERRORS");
        }

        if (query.GetValueOrDefault("_sSort") is not "a_to_z")
        {
            return InputError("_sSort", "VALUE_NOT_ALLOWED", "Value 'most_items' not recognized");
        }

        var level = tree.Where(node => ((long?)node["_idParentCategoryRow"] ?? 0) == (parent ?? 0))
            .Select(node => (JsonNode)new JsonObject
            {
                ["_idRow"] = node["_idRow"]?.DeepClone(),
                ["_sName"] = node["_sName"]?.DeepClone(),
                ["_nCategoryCount"] = tree.Count(child => (long?)child["_idParentCategoryRow"] == (long?)node["_idRow"]),
                ["_sUrl"] = node["_sProfileUrl"]?.DeepClone(),
                ["_sIconUrl"] = (string?)node["_sIconUrl"] ?? string.Create(CultureInfo.InvariantCulture, $"https://images.gamebanana.com/img/ico/ModCategory/{(long?)node["_idRow"]}.png"),
            });
        return (HttpStatusCode.OK, Encoding.UTF8.GetBytes(new JsonArray([.. level]).ToJsonString()));
    }

    private (HttpStatusCode, byte[]) Multi(string section, Dictionary<string, string> query)
    {
        var ids = query.GetValueOrDefault("_csvRowIds", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).ToList();
        var records = Records(section);
        var rows = new JsonArray();
        foreach (var id in ids)
        {
            if (records.FirstOrDefault(record => (long?)record["_idRow"] == id) is not { } record)
            {
                return InputError("_csvRowIds", "NO_SUCH_RECORD", string.Create(CultureInfo.InvariantCulture, $"Record {section}.{id} doesn't exist"));
            }

            var row = new JsonObject
            {
                ["_idRow"] = id,
                ["_bIsTrashed"] = (bool?)record["_bIsTrashed"] ?? false,
                ["_bIsWithheld"] = (bool?)record["_bIsWithheld"] ?? false,
                ["_bIsPrivate"] = (bool?)record["_bIsPrivate"] ?? false,
            };

            if (query.GetValueOrDefault("_csvProperties", "").Contains("_nDownloadCount", StringComparison.Ordinal))
            {
                row["_nDownloadCount"] = (long?)record["_nDownloadCount"] ?? 0;
                row["_nLikeCount"] = (long?)record["_nLikeCount"] ?? 0;
                row["_nViewCount"] = (long?)record["_nViewCount"] ?? 0;
                if (SuperCategory(section, record) is { } parent)
                {
                    row["_aSuperCategory"] = parent;
                }

                row["_aCategory"] = (record["_aSubCategory"] ?? record["_aRootCategory"])?.DeepClone();
                row["_aRootCategory"] = record["_aRootCategory"]?.DeepClone();
            }

            if (query.GetValueOrDefault("_csvProperties", "").Contains("_aFiles", StringComparison.Ordinal))
            {
                var path = PathOf(section, id);
                var profile = File.Exists(path) ? JsonNode.Parse(WithArchives(File.ReadAllBytes(path)), documentOptions: _reading) : null;
                var files = profile?["_aFiles"]?.AsArray();
                row["_sVersion"] = profile?["_sVersion"]?.DeepClone();
                row["_aFiles"] = files is { Count: > 0 } ? files.DeepClone() : null;
            }

            rows.Add(row);
        }

        return (HttpStatusCode.OK, Encoding.UTF8.GetBytes(rows.ToJsonString()));
    }

    private JsonObject? SuperCategory(string section, JsonObject record)
    {
        var leaf = (record["_aSubCategory"] ?? record["_aRootCategory"])?["_sProfileUrl"]?.GetValue<string>();
        if (leaf is null || !long.TryParse(leaf[(leaf.LastIndexOf('/') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var leafId))
        {
            return null;
        }

        var tree = CategoryTree(section);
        var parentId = (long?)tree.FirstOrDefault(category => (long?)category["_idRow"] == leafId)?["_idParentCategoryRow"];
        return tree.FirstOrDefault(category => parentId is > 0 && (long?)category["_idRow"] == parentId) is { } parent
            ? new JsonObject { ["_idRow"] = parentId, ["_sName"] = (string?)parent["_sName"], ["_sIconUrl"] = (string?)parent["_sIconUrl"] }
            : null;
    }

    private sealed class PacedStream(Stream inner, long bytesPerSecond) : Stream
    {
        private const int ChunkBytes = 64 * 1024;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, ChunkBytes)], cancellationToken);
            if (read > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds((double)read / bytesPerSecond), cancellationToken);
            }

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

internal sealed record SyntheticFile(long Id, string Name, long Size, IReadOnlyList<string> Variants)
{
    public byte[] Build() => SyntheticArchive.Build(Name, Size, variants: Variants);

    public static SyntheticFile? Read(JsonObject file) =>
        (long?)file["_idRow"] is { } id && (string?)file["_sFile"] is { } name && (long?)file["_nFilesize"] is { } size
            ? new(id, name, size, [.. file["_aSyntheticVpks"]?.AsArray().Select(variant => (string?)variant).OfType<string>() ?? []])
            : null;
}
