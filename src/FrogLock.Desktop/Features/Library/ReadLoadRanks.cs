using System.Collections.Concurrent;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Profiles;

namespace FrogLock.Desktop.Features.Library;

public sealed class ReadLoadRanks(ILibraryStore library, IInspectionStore inspections, IPackageWorker worker, LibraryImages images)
{
    private readonly ConcurrentDictionary<Sha256, int> _files = new();

    public async Task<LoadRanks> ExecuteAsync(CancellationToken cancellationToken)
    {
        var entries = await Task.Run(() => library.Entries().Select(entry => (entry.Id, entry.Release?.Item, Files: FilesOf(entry))).ToList(), cancellationToken).ConfigureAwait(false);
        var known = await images.KnownRanksAsync([.. entries.Select(entry => entry.Item).OfType<FrogLock.Core.Catalog.ProviderItemId>().Distinct()], cancellationToken).ConfigureAwait(false);
        return new LoadRanks(entries.ToDictionary(entry => entry.Id, entry =>
            (entry.Item is { } item && known.TryGetValue(item, out var rank) ? rank : new LoadRank(LoadGroup.HeroSkins)) with { Files = entry.Files }));
    }

    private int? FilesOf(LibraryEntry entry)
    {
        if (entry.Selection is not { } selection)
        {
            return null;
        }

        var total = 0;
        foreach (var set in selection.Sets)
        {
            var directory = IndexVpkSets.DirectoryOf(set);
            if (!_files.TryGetValue(directory, out var files))
            {
                if (inspections.FindReport(entry.PackageOf(set), worker.Inspector)?.Sets.FirstOrDefault(inspected => inspected.Files[0].Sha256 == directory) is not { } counted)
                {
                    return null;
                }

                files = _files[directory] = counted.Entries;
            }

            total += files;
        }

        return total;
    }
}
