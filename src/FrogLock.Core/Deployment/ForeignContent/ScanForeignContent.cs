using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment.ForeignContent;

public static class ScanForeignContent
{
    public const string ConventionalFolder = "addons";

    private const string CitadelPrefix = "citadel/";

    public static IReadOnlyList<ObservedFile> Execute(BaseState observed)
    {
        ArgumentNullException.ThrowIfNull(observed);
        var listed = (observed.Manifest?.Files ?? []).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        return [.. observed.Files.Where(file => !listed.Contains(file.Path)).OrderBy(file => file.Path, StringComparer.Ordinal)];
    }

    public static IReadOnlyList<ForeignMount>? Mounts(BaseState observed)
    {
        ArgumentNullException.ThrowIfNull(observed);
        if (!GameInfoDocument.TryParse(observed.GameInfo, out var document, out _))
        {
            return null;
        }

        var markers = document.Markers;
        var block = markers.Count == 2 ? (markers[0].Start, markers[1].End) : ((int, int)?)null;
        var outside = document.Entries.Where(entry => block is not { } b || entry.End <= b.Item1 || entry.Start >= b.Item2).ToList();
        int? managedAt = block?.Item1 ?? outside.FirstOrDefault(IsAnchor)?.Start;
        return [.. outside.Where(IsForeignMount).Select(entry => new ForeignMount(entry, managedAt is { } at ? entry.Start < at : null))];
    }

    public static IReadOnlyList<ForeignFolder> Folders(BaseState observed, IManagedTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var folders = new List<ForeignFolder>();
        foreach (var mount in Mounts(observed) ?? [])
        {
            folders.Add(new ForeignFolder(mount.CitadelFolder, mount, mount.CitadelFolder is { } folder ? tree.ListOutside(folder) : []));
        }

        if (!folders.Any(folder => string.Equals(folder.Folder, ConventionalFolder, StringComparison.OrdinalIgnoreCase))
            && tree.ListOutside(ConventionalFolder) is { Count: > 0 } files)
        {
            folders.Add(new ForeignFolder(ConventionalFolder, null, files));
        }

        return folders;
    }

    internal static string? CitadelFolderOf(string value)
    {
        var path = value.Replace('\\', '/').TrimEnd('/');
        if (!path.StartsWith(CitadelPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var folder = path[CitadelPrefix.Length..];
        return folder.Length == 0 || folder.Split('/').Any(part => part is "" or "." or ".." || part.Contains('*', StringComparison.Ordinal))
            ? null
            : folder;
    }

    private static bool IsForeignMount(SearchPathEntry entry) =>
        entry.IsActive
        && (entry.Key.StartsWith("Game", StringComparison.OrdinalIgnoreCase) || entry.Key.Equals("Mod", StringComparison.OrdinalIgnoreCase))
        && entry.Value.Replace('\\', '/').TrimEnd('/').Contains('/', StringComparison.Ordinal)
        && !(CitadelFolderOf(entry.Value) ?? "").StartsWith("froglock_", StringComparison.OrdinalIgnoreCase);

    private static bool IsAnchor(SearchPathEntry entry) =>
        entry.IsActive
        && entry.Key.Equals("Game", StringComparison.OrdinalIgnoreCase)
        && entry.Value.Equals("citadel", StringComparison.OrdinalIgnoreCase);
}

public sealed record ForeignMount(SearchPathEntry Entry, bool? LoadsBeforeManaged)
{
    public string? CitadelFolder { get; } = ScanForeignContent.CitadelFolderOf(Entry.Value);
}

public sealed record ForeignFolder(string? Folder, ForeignMount? Mount, IReadOnlyList<ObservedFile> Files);
