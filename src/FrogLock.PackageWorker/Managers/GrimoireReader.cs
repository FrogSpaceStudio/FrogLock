using System.Globalization;
using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Managers;

internal static class GrimoireReader
{
    private const string Generated = "locker:";

    private const string Addons = "addons";
    private const string Disabled = "addons/.disabled";

    public static ManagerReport? Read(JsonElement? metadata, JsonElement? profiles)
    {
        if (!metadata.IsObject())
        {
            return null;
        }

        var rows = metadata.Fields().Where(row => row.Value.ValueKind == JsonValueKind.Object && !row.Name.StartsWith(Generated, StringComparison.Ordinal))
            .Select(row => RowOf(row.Name, row.Value)).OfType<Row>().ToList();
        return new ManagerReport
        {
            Verdict = ManagerVerdict.Completed,
            Mods = [.. rows.GroupBy(row => row.Group, StringComparer.Ordinal).Select(group => Mod(group.Key, [.. group]))],
            Profiles = [.. profiles.Items().Select(profile => Profile(profile, rows)).OfType<ManagerProfile>()],
        };
    }

    private static Row? RowOf(string key, JsonElement row)
    {
        var slash = key.LastIndexOf('/');
        var (folder, name) = slash < 0 ? (Addons, key) : (key[..slash], key[(slash + 1)..]);
        var parked = slash < 0 ? Disabled : Disabled + "/" + folder;
        List<string> paths = [.. new[] { ManagerJson.VpkPath(folder, name), ManagerJson.VpkPath(parked, name) }.OfType<string>()];
        if (paths.Count == 0)
        {
            return null;
        }

        var id = row.Get("gameBananaId").Id();
        ManagerSection? section = (id, row.Get("sourceSection").Text()) switch
        {
            (null, _) or (_, "Wip") => null,
            (_, "Sound") => ManagerSection.Sound,
            _ => ManagerSection.Mod,
        };
        var group = id is not null ? string.Create(CultureInfo.InvariantCulture, $"{section?.ToString() ?? "Wip"}:{id}")
            : row.Get("localGroupId").Name() is { } local ? "local:" + local
            : "file:" + key;
        return new Row(key, group, row.Get("modName").Name() ?? row.Get("sourceFileName").Name(), section, id, row.Get("gameBananaFileId").Id(),
            row.Get("sha256").Sha256(), paths);
    }

    private static ManagerMod Mod(string key, List<Row> rows)
    {
        var fileIds = rows.Select(row => row.FileId).Distinct().ToList();
        return new ManagerMod
        {
            Key = key,
            Name = rows.Select(row => row.Name).FirstOrDefault(name => name is not null),
            Section = rows[0].Section,
            SubmissionId = rows[0].Section is null ? null : rows[0].SubmissionId,
            FileId = rows[0].Section is null || fileIds.Count != 1 ? null : fileIds[0],
            Files = [.. rows.Select(row => new ManagerFile { Paths = row.Paths, Sha256 = row.Sha256 })],
        };
    }

    private static ManagerProfile? Profile(JsonElement profile, List<Row> rows)
    {
        if (profile.Get("name").Name() is not { } name)
        {
            return null;
        }

        var mods = profile.Get("mods").Items().Where(entry => !entry.Get("enabled").IsFalse())
            .Select((entry, index) => (Entry: entry, Position: entry.Get("priority").Number() ?? index))
            .OrderBy(entry => entry.Position)
            .Select(entry => Find(entry.Entry, rows)?.Group).OfType<string>();
        return new ManagerProfile { Name = name, Active = false, Mods = [.. mods.Distinct(StringComparer.Ordinal)] };
    }

    private static Row? Find(JsonElement entry, List<Row> rows)
    {
        var sha = entry.Get("sha256").Sha256();
        var id = entry.Get("gameBananaId").Id();
        var file = entry.Get("gameBananaFileId").Id();
        var name = entry.Get("fileName").Text();
        return rows.Find(row => sha is not null && row.Sha256 == sha)
            ?? rows.Find(row => id is not null && row.SubmissionId == id && row.FileId == file)
            ?? rows.Find(row => id is not null && row.SubmissionId == id)
            ?? rows.Find(row => row.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record Row(string Key, string Group, string? Name, ManagerSection? Section, long? SubmissionId, long? FileId, string? Sha256, IReadOnlyList<string> Paths);
}
