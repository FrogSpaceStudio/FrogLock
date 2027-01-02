using System.Globalization;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;

namespace FrogLock.Core.Migration;

public sealed class FindOtherMods(IOtherManagers managers, IGameModFiles files, TimeProvider time)
{
    private static readonly HashSet<string> _generated =
        new(["grimoire/pak01_dir.vpk", "grimoire/pak02_dir.vpk", "grimoire/pak03_dir.vpk", "grimoire/pak04_dir.vpk"], StringComparer.OrdinalIgnoreCase);

    public bool MayHaveMods(string gameRoot, ReadOnlyMemory<byte> gameInfo) => files.List(gameRoot, LoadedFolders(gameInfo)).Any(IsMod);

    public async Task<ImportPreview> ExecuteAsync(string gameRoot, ReadOnlyMemory<byte> gameInfo, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameRoot);
        var loaded = LoadedFolders(gameInfo);
        var listed = files.List(gameRoot, loaded);
        if (listed.Count == 0)
        {
            return ImportPreview.Nothing;
        }

        var search = new Search(listed, files, loaded, time);
        var notRead = new List<ModManager>();
        foreach (var manager in managers.Present(gameRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await search.AddAsync(await managers.ReadAsync(manager, gameRoot, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is ManagerNotReadException or WorkerFailedException)
            {
                notRead.Add(manager);
            }
        }

        return search.Finish(notRead);
    }

    private static bool IsMod(GameModFile file) => !_generated.Contains(file.Path) && !AdoptForeignFiles.IsChunk(file.Name);

    internal static bool IsGenerated(GameModFile file) => file.Name.Length > 8 && _generated.Contains($"{file.Folder}/{file.Name[..^8]}_dir.vpk");

    internal static int? SlotOf(string name) =>
        name.Length == 13 && name.StartsWith("pak", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var slot) ? slot : null;

    private static IReadOnlyList<string> LoadedFolders(ReadOnlyMemory<byte> gameInfo) =>
        GameInfoDocument.TryParse(gameInfo, out var document, out _) ? GameInfoPatcher.ForeignFolders(document) : [];

    private sealed class Search(IReadOnlyList<GameModFile> listed, IGameModFiles files, IReadOnlyList<string> loaded, TimeProvider time)
    {
        private readonly Dictionary<string, GameModFile> _byPath = listed.Where(IsMod)
            .ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Sha256> _hashes = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _mounted = [.. loaded];

        private readonly Dictionary<string, Draft> _owner = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Draft> _drafts = [];
        private readonly List<(ModManager Manager, ClaimedProfile Profile, Dictionary<string, Draft> Mods)> _profiles = [];
        private readonly Dictionary<ModManager, int> _missing = [];

        public async Task AddAsync(ManagerLibrary library, CancellationToken cancellationToken)
        {
            var mine = new Dictionary<string, Draft>(StringComparer.Ordinal);
            _missing[library.Manager] = 0;
            foreach (var mod in library.Mods)
            {
                var originals = new List<GameModFile>();
                var copies = new List<GameModFile>();
                foreach (var claimed in mod.Files)
                {
                    var found = await FindAsync(claimed, cancellationToken).ConfigureAwait(false);
                    if (found.Count > 0)
                    {
                        var original = found.FirstOrDefault(file => PositionOf(file) is not null) ?? found[0];
                        originals.Add(original);
                        copies.AddRange(found.Where(file => file != original));
                    }
                }

                if (originals.Count == 0)
                {
                    _missing[library.Manager]++;
                    continue;
                }

                var known = _owner.GetValueOrDefault(originals[0].Path) ?? _drafts.Find(draft => mod.Item is not null && draft.Item == mod.Item);
                if (known is null)
                {
                    known = new Draft(library.Manager, originals) { Name = mod.Name, Item = mod.Item, File = mod.File };
                    _drafts.Add(known);
                }
                else
                {
                    known.Join(library.Manager, mod, originals, PositionOf);
                }

                known.Copies.AddRange(copies);
                foreach (var file in originals.Concat(copies))
                {
                    _owner.TryAdd(file.Path, known);
                }

                mine[mod.Key] = known;
            }

            _profiles.AddRange(library.Profiles.Select(profile => (library.Manager, profile, mine)));
        }

        public ImportPreview Finish(List<ModManager> notRead)
        {
            foreach (var file in _byPath.Values.Where(file => !_owner.ContainsKey(file.Path)).ToList())
            {
                _drafts.Add(new Draft(null, [file]));
            }

            var now = time.GetUtcNow();
            var order = _drafts.Select(draft => (Draft: draft, Position: draft.Files.Select(PositionOf).Where(position => position is not null).Min()))
                .OrderBy(mod => mod.Position is null).ThenBy(mod => mod.Position?.Mount).ThenBy(mod => mod.Position?.Slot)
                .ThenBy(mod => mod.Draft.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            var mods = new Dictionary<Draft, FoundMod>();
            foreach (var (draft, position) in order)
            {
                mods.Add(draft, new FoundMod(Guid.CreateVersion7(now), draft.Title, draft.Manager, draft.Item, draft.File, draft.Files,
                    position is null ? null : mods.Count, draft.Files.Any(HasChunks) ? ImportRefusal.Chunked : null)
                {
                    AlsoIn = [.. draft.AlsoIn],
                    Copies = [.. draft.Copies.Where(copy => !draft.Files.Contains(copy)).Distinct()],
                });
            }

            List<FoundProfile> profiles = [.. _profiles.Select(profile => new FoundProfile(profile.Manager, profile.Profile.Name, profile.Profile.Active,
                [.. profile.Profile.Mods.Select(key => profile.Mods.GetValueOrDefault(key)).OfType<Draft>().Select(draft => mods[draft])
                    .Where(mod => mod.CanImport).Select(mod => mod.Id).Distinct()]))];
            List<FoundMod> all = [.. mods.Values];
            var sources = _missing.Keys.Select(manager => (ModManager?)manager).Append(null).Select(manager => new ImportSource(
                manager,
                all.Count(mod => mod.CanImport && mod.IsFrom(manager)),
                profiles.Count(profile => profile.Manager == manager),
                all.Where(mod => mod.Manager == manager).SelectMany(mod => mod.Files.Concat(mod.Copies)).Sum(file => file.Size),
                manager is { } known ? _missing[known] : 0));
            return new ImportPreview(all, profiles,
                [.. sources.Where(source => source.Mods > 0 || source.Missing > 0), .. notRead.Select(manager => new ImportSource(manager, 0, 0, 0, 0, NotRead: true))]);
        }

        private async Task<List<GameModFile>> FindAsync(ClaimedFile claimed, CancellationToken cancellationToken)
        {
            if (claimed.Paths.Count > 0)
            {
                return [.. claimed.Paths.Select(path => _byPath.GetValueOrDefault(path)).OfType<GameModFile>()];
            }

            var found = new List<GameModFile>();
            foreach (var file in _byPath.Values.Where(file => claimed.Sha256 is not null && (claimed.Size is null || file.Size == claimed.Size)))
            {
                if (!_hashes.TryGetValue(file.Path, out var sha))
                {
                    _hashes[file.Path] = sha = await files.HashAsync(file, cancellationToken).ConfigureAwait(false);
                }

                if (sha == claimed.Sha256)
                {
                    found.Add(file);
                }
            }

            return found;
        }

        private (int Mount, int Slot)? PositionOf(GameModFile file)
        {
            var mount = _mounted.FindIndex(folder => folder.Equals(file.Folder, StringComparison.OrdinalIgnoreCase));
            return mount >= 0 && SlotOf(file.Name) is { } slot ? (mount, slot) : null;
        }

        private bool HasChunks(GameModFile file) => AdoptForeignFiles.RefusalOf(file.Name, listed.Where(other => other.Folder.Equals(file.Folder, StringComparison.OrdinalIgnoreCase)).Select(other => other.Name)) is not null;
    }

    private sealed class Draft(ModManager? manager, List<GameModFile> files)
    {
        public ModManager? Manager { get; } = manager;

        public List<GameModFile> Files { get; private set; } = files;

        public List<GameModFile> Copies { get; } = [];

        public HashSet<ModManager> AlsoIn { get; } = [];

        public string? Name { get; init; }

        public Catalog.ProviderItemId? Item { get; set; }

        public Catalog.ProviderFileId? File { get; set; }

        public string Title => Name ?? NameOf(Files[0].Name);

        public void Join(ModManager other, ClaimedMod mod, List<GameModFile> found, Func<GameModFile, (int, int)?> position)
        {
            if (other != Manager)
            {
                AlsoIn.Add(other);
            }

            if (Item is null)
            {
                Item = mod.Item;
                File = mod.File;
            }

            if (!Files.Any(file => position(file) is not null) && found.Any(file => position(file) is not null))
            {
                Copies.AddRange(Files);
                Files = found;
            }
            else
            {
                Copies.AddRange(found);
            }
        }

        private static string NameOf(string file)
        {
            const string directory = "_dir.vpk";
            return file.EndsWith(directory, StringComparison.OrdinalIgnoreCase) && file.Length > directory.Length ? file[..^directory.Length] : System.IO.Path.GetFileNameWithoutExtension(file);
        }
    }
}
