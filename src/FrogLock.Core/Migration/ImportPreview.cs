using FrogLock.Core.Catalog;

namespace FrogLock.Core.Migration;

public sealed record ImportPreview(IReadOnlyList<FoundMod> Mods, IReadOnlyList<FoundProfile> Profiles, IReadOnlyList<ImportSource> Sources)
{
    public static ImportPreview Nothing { get; } = new([], [], []);

    public bool HasMods => Mods.Any(mod => mod.CanImport);
}

public sealed record ImportSource(ModManager? Manager, int Mods, int Profiles, long Bytes, int Missing, bool NotRead = false);

public sealed record FoundMod(
    Guid Id,
    string Name,
    ModManager? Manager,
    ProviderItemId? Item,
    ProviderFileId? File,
    IReadOnlyList<GameModFile> Files,
    int? LoadOrder,
    ImportRefusal? Refusal)
{
    public bool CanImport => Refusal is null;

    public bool IsLoaded => LoadOrder is not null;

    public IReadOnlyList<ModManager> AlsoIn { get; init; } = [];

    public IReadOnlyList<GameModFile> Copies { get; init; } = [];

    public bool IsFrom(ModManager? manager) => Manager == manager || (manager is { } known && AlsoIn.Contains(known));
}

public sealed record FoundProfile(ModManager Manager, string Name, bool Active, IReadOnlyList<Guid> Mods);

public enum ImportRefusal
{
    Chunked,
}
