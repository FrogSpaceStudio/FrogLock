using System.Collections.Concurrent;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;

namespace FrogLock.Core.Migration;

public sealed class ListOtherMods(IOtherManagers managers, IGameModFiles files)
{
    public static IReadOnlyList<ModManager> Order { get; } = [ModManager.Hideout, ModManager.DeadlockModManager, ModManager.Grimoire];

    private readonly ConcurrentDictionary<GameModFile, Sha256> _hashes = new();

    public async Task<OtherMods> ExecuteAsync(string gameRoot, ReadOnlyMemory<byte> gameInfo, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        var (looked, mounted) = Folders(gameInfo);
        var packs = List(gameRoot, looked)
            .GroupBy(file => $"{file.Folder}/{StemOf(file.Name)}", StringComparer.OrdinalIgnoreCase).Select(Pack.Of).ToList();
        if (packs.Count == 0)
        {
            return new OtherMods([], []);
        }

        var notRead = new List<ModManager>();
        foreach (var manager in managers.Present(gameRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await ClaimAsync(packs, await managers.ReadAsync(manager, gameRoot, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is ManagerNotReadException or WorkerFailedException)
            {
                notRead.Add(manager);
            }
        }

        return new OtherMods(Share(packs, mounted, [.. looked.Where(folder => !mounted.Contains(folder))]), notRead);
    }

    public long Measure(string gameRoot, ReadOnlyMemory<byte> gameInfo)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        return List(gameRoot, Folders(gameInfo).Looked).Sum(file => file.Size);
    }

    private static (IReadOnlyList<string> Looked, HashSet<string> Mounted) Folders(ReadOnlyMemory<byte> gameInfo) =>
        GameInfoDocument.TryParse(gameInfo, out var document, out _)
            ? (GameInfoPatcher.ForeignFolders(document), GameInfoPatcher.ForeignMounts(document).Select(GameInfoPatcher.FolderIn).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase))
            : ([], []);

    private IEnumerable<GameModFile> List(string gameRoot, IReadOnlyList<string> looked) => files.List(gameRoot, looked).Where(file => !FindOtherMods.IsGenerated(file));

    private async Task ClaimAsync(List<Pack> packs, ManagerLibrary library, CancellationToken cancellationToken)
    {
        var on = library.Profiles.Where(profile => profile.Active).SelectMany(profile => profile.Mods).ToHashSet(StringComparer.Ordinal);
        var saysWhichIsOn = library.Profiles.Any(profile => profile.Active);
        var reachable = packs.Where(pack => OwnerOf(pack.Main) is not { } owner || owner == library.Manager).ToList();
        foreach (var mod in library.Mods)
        {
            foreach (var claimed in mod.Files)
            {
                foreach (var pack in reachable)
                {
                    var named = claimed.Paths.Contains(pack.Main.Path, StringComparer.OrdinalIgnoreCase);
                    if (named || (claimed.Paths.Count == 0 && claimed.Sha256 is { } sha && (claimed.Size is null || claimed.Size == pack.Main.Size)
                        && await ContentOfAsync(pack.Main, cancellationToken).ConfigureAwait(false) == sha))
                    {
                        pack.Claims.Add(new Claim(library.Manager, mod, saysWhichIsOn ? on.Contains(mod.Key) : named && !IsParked(pack.Main), named));
                    }
                }
            }
        }
    }

    private async Task<Sha256?> ContentOfAsync(GameModFile file, CancellationToken cancellationToken)
    {
        if (_hashes.TryGetValue(file, out var known))
        {
            return known;
        }

        try
        {
            return _hashes[file] = await files.HashAsync(file, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsParked(GameModFile file) => file.Path.Contains("/.disabled/", StringComparison.OrdinalIgnoreCase);

    private static List<OtherMod> Share(List<Pack> packs, HashSet<string> mounted, HashSet<string> unmounted)
    {
        var mods = new List<(Claim? Claim, ModManager? Manager, List<Pack> Packs, HashSet<ModManager> SharedWith)>();
        foreach (var pack in packs)
        {
            var claims = pack.Claims.Any(claim => claim.Named) ? pack.Claims.Where(claim => claim.Named).ToList() : pack.Claims;
            var claim = claims.OrderBy(claim => !claim.IsOn).ThenBy(claim => RankOf(claim.Manager)).FirstOrDefault();
            var known = claim is null ? default : mods.Find(mod => mod.Claim is { } other && other.Manager == claim.Manager && other.Mod.Key == claim.Mod.Key);
            if (known.Packs is null)
            {
                known = (claim, claim?.Manager ?? OwnerOf(pack.Main), [], []);
                mods.Add(known);
            }

            known.Packs.Add(pack);
            known.SharedWith.UnionWith(claims.Select(other => other.Manager).Where(other => other != claim!.Manager));
        }

        return [.. mods.Select(mod => new OtherMod(mod.Manager, mod.Claim?.Mod.Name ?? mod.Packs[0].Name, mod.Claim?.Mod.Item,
                [.. mod.Packs.SelectMany(pack => pack.Files)], mod.Packs.Any(pack => IsLoaded(pack.Main, mounted)))
            {
                WasUnmounted = mod.Packs.Any(pack => IsLoaded(pack.Main, unmounted)),
                SharedWith = [.. mod.SharedWith.OrderBy(manager => RankOf(manager))],
                AlsoIn = [.. mods.Where(other => mod.Claim?.Mod.Item is { } item && other.Claim?.Mod.Item == item && other.Manager != mod.Manager)
                    .Select(other => other.Claim!.Manager).Except(mod.SharedWith).Distinct().OrderBy(manager => RankOf(manager))],
            })
            .OrderBy(mod => RankOf(mod.Manager)).ThenByDescending(mod => mod.Size).ThenBy(mod => mod.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static int RankOf(ModManager? manager) => manager is { } known ? Order.TakeWhile(other => other != known).Count() : Order.Count;

    private static ModManager? OwnerOf(GameModFile file)
    {
        var folder = file.Path.Split('/')[0];
        return folder.StartsWith("hideout_", StringComparison.OrdinalIgnoreCase) ? ModManager.Hideout
            : folder.Equals("grimoire", StringComparison.OrdinalIgnoreCase) ? ModManager.Grimoire
            : null;
    }

    private static bool IsLoaded(GameModFile file, HashSet<string> mounted) => mounted.Contains(file.Folder) && FindOtherMods.SlotOf(file.Name) is not null;

    private static string StemOf(string name) =>
        name.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase) || AdoptForeignFiles.IsChunk(name) ? name[..^8] : name;

    private sealed record Claim(ModManager Manager, ClaimedMod Mod, bool IsOn, bool Named);

    private sealed class Pack(GameModFile main, IReadOnlyList<GameModFile> files)
    {
        public GameModFile Main { get; } = main;

        public IReadOnlyList<GameModFile> Files { get; } = files;

        public List<Claim> Claims { get; } = [];

        public string Name => StemOf(Main.Name) is { Length: > 0 } stem && stem != Main.Name ? stem : System.IO.Path.GetFileNameWithoutExtension(Main.Name);

        public static Pack Of(IEnumerable<GameModFile> files)
        {
            var ordered = files.OrderBy(file => AdoptForeignFiles.IsChunk(file.Name)).ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return new Pack(ordered[0], ordered);
        }
    }
}

public sealed record OtherMods(IReadOnlyList<OtherMod> Mods, IReadOnlyList<ModManager> NotRead);

public sealed record OtherMod(ModManager? Manager, string Name, ProviderItemId? Item, IReadOnlyList<GameModFile> Files, bool IsLoaded)
{
    public long Size => Files.Sum(file => file.Size);

    public bool WasUnmounted { get; init; }

    public IReadOnlyList<ModManager> SharedWith { get; init; } = [];

    public IReadOnlyList<ModManager> AlsoIn { get; init; } = [];
}
