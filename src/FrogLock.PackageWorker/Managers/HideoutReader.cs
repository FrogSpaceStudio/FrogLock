using System.Text.Json;
using FrogLock.Contracts.Ipc.V1;

namespace FrogLock.PackageWorker.Managers;

internal static class HideoutReader
{
    public static ManagerReport? Read(JsonElement? library, string gameRoot)
    {
        if (library.Get("schemaVersion").Id() is null || library.Get("records") is not { ValueKind: JsonValueKind.Array } records)
        {
            return null;
        }

        var mods = records.EnumerateArray().Where(record => IsSameFolder(record.Get("gameRoot").Text(), gameRoot))
            .Select(Mod).OfType<ManagerMod>().DistinctBy(mod => mod.Key).ToList();
        var known = mods.Select(mod => mod.Key).ToHashSet(StringComparer.Ordinal);
        var book = library.Get("profiles");
        var active = book.Get("active").Text();
        return new ManagerReport
        {
            Verdict = ManagerVerdict.Completed,
            Mods = mods,
            Profiles = [.. book.Get("profiles").Items().Select(profile => Profile(profile, active, known, gameRoot)).OfType<ManagerProfile>()],
        };
    }

    private static ManagerMod? Mod(JsonElement record)
    {
        if (record.Get("installId").Text() is not { Length: > 0 } key)
        {
            return null;
        }

        var sets = record.Get("sets").Items().ToList();
        var published = sets.Where(set => set.Get("submissionId").Id() is not null).Select(set => (JsonElement?)set).FirstOrDefault();
        ManagerSection? section = published.Get("submissionKind").Text() switch
        {
            "Mod" => ManagerSection.Mod,
            "Sound" => ManagerSection.Sound,
            _ => null,
        };
        var fileIds = sets.Select(set => set.Get("fileId").Id()).Distinct().ToList();
        return new ManagerMod
        {
            Key = key,
            Name = record.Get("title").Name(),
            Section = section,
            SubmissionId = section is null ? null : published.Get("submissionId").Id(),
            FileId = section is null || fileIds.Count != 1 ? null : fileIds[0],
            Files = [.. sets.SelectMany(set => set.Get("files").Items()).Where(file => file.Get("part").Text() == "dir")
                .Select(file => new ManagerFile { Paths = [], Sha256 = file.Get("sha256").Sha256(), Bytes = file.Get("sizeBytes").Id() })
                .Where(file => file.Sha256 is not null)],
        };
    }

    private static ManagerProfile? Profile(JsonElement profile, string? active, HashSet<string> known, string gameRoot)
    {
        if (profile.Get("name").Name() is not { } name)
        {
            return null;
        }

        var enabled = profile.Get("enabled").Texts().Where(known.Contains).ToList();
        var order = profile.Get("orders").Items().Where(candidate => IsSameFolder(candidate.Get("gameRoot").Text(), gameRoot))
            .SelectMany(candidate => candidate.Get("ids").Texts());
        return new ManagerProfile
        {
            Name = name,
            Active = active is not null && profile.Get("id").Text() == active,
            Mods = [.. order.Where(enabled.Contains).Concat(enabled).Distinct(StringComparer.Ordinal)],
        };
    }

    private static bool IsSameFolder(string? one, string other) =>
        one is not null && Normal(one).Equals(Normal(other), StringComparison.OrdinalIgnoreCase);

    private static string Normal(string path) => path.Replace('\\', '/').TrimEnd('/');
}
