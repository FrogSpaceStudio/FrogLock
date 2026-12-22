using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Managers;

internal static partial class DeadlockModManagerReader
{
    private const string BaseFolder = "addons";

    private const long ManifestVersion = 3;

    public static ManagerReport? Read(JsonElement? state, IReadOnlyList<(string Folder, JsonElement? Json)> files)
    {
        if (files.Any(file => !file.Json.IsObject() || file.Json.Get("version").Id() > ManifestVersion))
        {
            return null;
        }

        var config = state.Get("local-config");
        var saved = (config.Text() is { } text ? ManagerJson.Parse(Encoding.UTF8.GetBytes(text)) : config).Get("state");
        if (!saved.IsObject() && files.Count == 0)
        {
            return null;
        }

        var active = saved.Get("activeProfileId").Text();
        var profiles = saved.Get("profiles").Fields().Where(profile => profile.Value.ValueKind == JsonValueKind.Object)
            .Select(profile => new Profile(profile.Value.Get("name").Name(), FolderOf(profile.Value), profile.Name == active, [.. profile.Value.Get("mods").Items()]))
            .OrderByDescending(profile => profile.Active).ToList();

        var said = profiles.Where(profile => profile.Active).SelectMany(profile => profile.Mods)
            .Concat(saved.Get("localMods").Items())
            .Concat(profiles.Where(profile => !profile.Active).SelectMany(profile => profile.Mods))
            .ToLookup(mod => mod.Get("remoteId").Text() ?? "", StringComparer.Ordinal);
        var entries = files.SelectMany(file => EntriesOf(file.Folder, file.Json))
            .OrderBy(entry => profiles.FindIndex(profile => profile.IsIn(entry.Folder)) is var at && at < 0 ? int.MaxValue : at).ToList();
        var keys = entries.Select(entry => entry.Key).Concat(said.Select(mod => mod.Key)).Where(key => key.Length > 0).Distinct(StringComparer.Ordinal);
        return new ManagerReport
        {
            Verdict = ManagerVerdict.Completed,
            Mods = [.. keys.Select(key => Mod(key, [.. said[key]], [.. entries.Where(entry => entry.Key == key)]))],
            Profiles = [.. profiles.Where(profile => profile.Name is not null).Select(profile => new ManagerProfile
            {
                Name = profile.Name!,
                Active = profile.Active,
                Mods = [.. entries.Where(entry => entry.Enabled && profile.IsIn(entry.Folder)).OrderBy(entry => entry.Order ?? double.MaxValue)
                    .Select(entry => entry.Key).Distinct(StringComparer.Ordinal)],
            })],
        };
    }

    private static ManagerMod Mod(string key, List<JsonElement> said, List<Entry> entries)
    {
        var sound = SoundId().Match(key);
        var id = ManagerJson.ParseId(sound.Success ? sound.Groups[1].Value : key);
        return new ManagerMod
        {
            Key = key,
            Name = said.Select(mod => mod.Get("name").Name()).FirstOrDefault(name => name is not null)
                ?? entries.Select(entry => entry.Original).FirstOrDefault(name => name is not null),
            Section = id is null ? null : sound.Success ? ManagerSection.Sound : ManagerSection.Mod,
            SubmissionId = id,
            FileId = id is null ? null : said.Select(FileIdOf).FirstOrDefault(file => file is not null),
            Files = [.. Files(entries)],
        };
    }

    private static IEnumerable<ManagerFile> Files(List<Entry> entries)
    {
        if (entries.Count == 0)
        {
            yield break;
        }

        var count = entries[0].Paths.Count;
        for (var index = 0; index < count; index++)
        {
            var paths = entries.SelectMany(entry => entry.Paths.Count == count ? [entry.Paths[index]] : index == 0 ? entry.Paths : [])
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count > 0)
            {
                yield return new ManagerFile { Paths = paths };
            }
        }
    }

    private static IEnumerable<Entry> EntriesOf(string folder, JsonElement? manifest) =>
        manifest.Get("mods").Fields().Where(mod => mod.Name.Length > 0).Select(mod =>
        {
            var enabled = mod.Value.Get("enabled").IsTrue();
            var where = enabled ? Shard(folder, mod.Value.Get("shard").Id() ?? 1) : folder;
            return new Entry(mod.Name, folder, enabled, mod.Value.Get("order").Number(),
                [.. mod.Value.Get(enabled ? "currentVpks" : "disabledVpks").Texts().Select(name => ManagerJson.VpkPath(where, name))],
                TitleOf(mod.Value.Get("originalVpkNames").Items().Select(name => ((JsonElement?)name).Name()).FirstOrDefault(name => name is not null)));
        });

    private static long? FileIdOf(JsonElement mod)
    {
        var chosen = mod.Get("selectedDownloads").Items().ToList();
        var download = chosen.Count == 1 ? chosen[0] : chosen.Count == 0 ? mod.Get("selectedDownload") : null;
        return download.Get("url").Text() is { } url && DownloadUrl().Match(url) is { Success: true } match ? ManagerJson.ParseId(match.Groups[1].Value) : null;
    }

    private static string FolderOf(JsonElement profile) => profile.Get("folderName").Text() is { Length: > 0 } name ? BaseFolder + "/" + name : BaseFolder;

    private static string? Shard(string folder, long shard) => shard switch
    {
        1 => folder,
        >= 2 and <= 10 when folder.StartsWith(BaseFolder, StringComparison.OrdinalIgnoreCase) =>
            string.Create(CultureInfo.InvariantCulture, $"{BaseFolder}{shard}{folder[BaseFolder.Length..]}"),
        _ => null,
    };

    private static string? TitleOf(string? file)
    {
        const string directory = "_dir.vpk";
        return file is null ? null
            : file.EndsWith(directory, StringComparison.OrdinalIgnoreCase) && file.Length > directory.Length ? file[..^directory.Length]
            : Path.GetFileNameWithoutExtension(file) is { Length: > 0 } title ? title : file;
    }

    [GeneratedRegex("^snd-([1-9][0-9]{0,17})$", RegexOptions.CultureInvariant)]
    private static partial Regex SoundId();

    [GeneratedRegex("(?:gamebanana\\.com/dl/|^gamebanana-file://[^/]+/)([1-9][0-9]{0,17})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DownloadUrl();

    private sealed record Profile(string? Name, string Folder, bool Active, IReadOnlyList<JsonElement> Mods)
    {
        public bool IsIn(string folder) => Folder.Equals(folder, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Entry(string Key, string Folder, bool Enabled, double? Order, IReadOnlyList<string?> Paths, string? Original);
}
