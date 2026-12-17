using FrogLock.Core.Deployment.ForeignContent;

namespace FrogLock.Core.Deployment.Drift;

public sealed class DetectDrift(IManagedTree tree, TimeProvider time)
{
    public DriftReport Execute(string build)
    {
        var observed = tree.Observe(build);
        return new DriftReport(observed, Of(observed), ScanForeignContent.Execute(observed), time.GetUtcNow());
    }

    internal static IReadOnlyList<DriftedFile> Of(BaseState observed)
    {
        var onDisk = observed.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        return [.. (observed.Manifest?.Files ?? [])
            .Select(entry => onDisk.GetValueOrDefault(entry.Path) switch
            {
                null => new DriftedFile(entry.Path, FileDrift.Missing),
                { ContentChanged: false } file when file.Identity == entry.Identity => null,
                _ => new DriftedFile(entry.Path, FileDrift.ChangedOutside),
            })
            .OfType<DriftedFile>()
            .OrderBy(file => file.Path, StringComparer.Ordinal)];
    }
}

public sealed record DriftReport(BaseState Observed, IReadOnlyList<DriftedFile> Drifted, IReadOnlyList<ObservedFile> Foreign, DateTimeOffset CheckedAt)
{
    public bool Outdates(BaseState planned) => !Observed.Reproduces(planned);
}

public sealed record DriftedFile(string Path, FileDrift Drift);

public enum FileDrift
{
    ChangedOutside,

    Missing,
}
