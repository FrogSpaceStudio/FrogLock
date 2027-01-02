using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public sealed class ListOwnMods(ILibraryStore library, IBlobStore blobs)
{
    public OwnMods Execute(IReadOnlyDictionary<Sha256, long> inGame) => OwnMods.Of(library.Entries(), blobs.Sizes(), inGame);
}

public sealed record OwnMods(IReadOnlyList<OwnMod> Mods, long Bytes, long LeftoverBytes)
{
    internal static OwnMods Of(IReadOnlyList<LibraryEntry> entries, IReadOnlyDictionary<Sha256, long> stored, IReadOnlyDictionary<Sha256, long> published)
    {
        var onDisk = stored.Keys.Concat(published.Keys).Distinct()
            .ToDictionary(artifact => artifact, artifact => stored.GetValueOrDefault(artifact) + published.GetValueOrDefault(artifact));
        var mods = entries.Select(entry => new OwnMod(entry, entry.Artifacts.Sum(artifact => onDisk.GetValueOrDefault(artifact)),
                entry.Sets.SelectMany(set => set.Members).Any(member => published.ContainsKey(member.Sha256))))
            .OrderByDescending(mod => mod.Size).ThenBy(mod => mod.Entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var held = entries.SelectMany(entry => entry.Artifacts).ToHashSet();
        return new OwnMods(mods, onDisk.Values.Sum(), onDisk.Where(artifact => !held.Contains(artifact.Key)).Sum(artifact => artifact.Value));
    }
}

public sealed record OwnMod(LibraryEntry Entry, long Size, bool InGame);
