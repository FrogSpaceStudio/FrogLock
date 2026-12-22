using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Catalog;

namespace FrogLock.Core.Migration;

public sealed record ImportOrder(IReadOnlyList<OrderedMod> Mods, IReadOnlyList<Guid> Loaded, OrderedProfile? LoadedProfile, IReadOnlyList<OrderedProfile> Profiles)
{
    public static ImportOrder Of(ImportPreview preview, IReadOnlySet<ModManager?> chosen, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(time);
        var mods = preview.Mods.Where(mod => mod.CanImport && chosen.Any(mod.IsFrom)).ToList();
        var ids = mods.Select(mod => mod.Id).ToHashSet();
        List<Guid> loaded = [.. mods.Where(mod => mod.IsLoaded).OrderBy(mod => mod.LoadOrder).Select(mod => mod.Id)];
        var profiles = preview.Profiles.Where(profile => chosen.Contains(profile.Manager))
            .Select(profile => (profile.Name, profile.Active, Mods: profile.Mods.Where(ids.Contains).ToList()))
            .Where(profile => profile.Mods.Count > 0).ToList();

        var live = profiles.Find(profile => profile.Active && loaded.ToHashSet().SetEquals(profile.Mods));
        OrderedProfile Ordered(string name, IReadOnlyList<Guid> entries) => new(Guid.CreateVersion7(time.GetUtcNow()), name, entries);
        return new ImportOrder(
            [.. mods.Select(mod => new OrderedMod(mod.Id, mod.Name, mod.Item?.Section, mod.Item?.Id, mod.File?.Id, [.. mod.Files.Select(file => file.FullPath)]))],
            loaded,
            loaded.Count == 0 ? null : Ordered(live.Name ?? mods[0].Manager?.ToString() ?? "Deadlock", loaded),
            [.. profiles.Where(profile => live.Name is null || profile != live).Select(profile => Ordered(profile.Name, profile.Mods))]);
    }

    public string ToInput() => JsonSerializer.Serialize(this, ImportOrderJson.Default.ImportOrder);

    public static ImportOrder Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            return JsonSerializer.Deserialize(input, ImportOrderJson.Default.ImportOrder) ?? throw new FormatException("La entrada de la importación está vacía.");
        }
        catch (JsonException exception)
        {
            throw new FormatException("La entrada de la importación no se entiende.", exception);
        }
    }
}

public sealed record OrderedMod(Guid Id, string Name, CatalogSection? Section, long? ItemId, long? FileId, IReadOnlyList<string> Files)
{
    [JsonIgnore]
    public ProviderItemId? Item => Section is { } section && ItemId is { } id ? new ProviderItemId(CatalogProvider.GameBanana, section, id) : null;
}

public sealed record OrderedProfile(Guid Id, string Name, IReadOnlyList<Guid> Mods);

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ImportOrder))]
internal sealed partial class ImportOrderJson : JsonSerializerContext;
