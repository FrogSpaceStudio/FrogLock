using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;

namespace FrogLock.Core.Migration;

public enum ModManager
{
    DeadlockModManager,
    Grimoire,
    Hideout,
}

public sealed record ManagerLibrary(ModManager Manager, IReadOnlyList<ClaimedMod> Mods, IReadOnlyList<ClaimedProfile> Profiles);

public sealed record ClaimedMod(string Key, string? Name, ProviderItemId? Item, ProviderFileId? File, IReadOnlyList<ClaimedFile> Files);

public sealed record ClaimedFile(IReadOnlyList<string> Paths, Sha256? Sha256, long? Size);

public sealed record ClaimedProfile(string Name, bool Active, IReadOnlyList<string> Mods);

public interface IOtherManagers
{
    IReadOnlyList<ModManager> Present(string gameRoot);

    Task<ManagerLibrary> ReadAsync(ModManager manager, string gameRoot, CancellationToken cancellationToken);
}

public interface IGameModFiles
{
    IReadOnlyList<GameModFile> List(string gameRoot, IReadOnlyList<string> folders);

    Task<Sha256> HashAsync(GameModFile file, CancellationToken cancellationToken);
}

public sealed record GameModFile(string Path, string FullPath, long Size)
{
    public DateTime ModifiedAt { get; init; }

    public string Folder => Path[..Path.LastIndexOf('/')];

    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    public ShownFile AsShown() => new(Path, Size, ModifiedAt);
}

public sealed class ManagerNotReadException(ModManager manager) : Exception($"Los datos de {manager} no se entienden.")
{
    public ModManager Manager { get; } = manager;
}
