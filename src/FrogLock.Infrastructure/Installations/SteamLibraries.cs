using System.ComponentModel;
using System.Runtime.Versioning;
using FrogLock.Core.Installations;

namespace FrogLock.Infrastructure.Installations;

[SupportedOSPlatform("windows")]
internal sealed class SteamLibraries
{
    private static readonly Lazy<IReadOnlyList<string>> _usualFolders = new(SteamLocatorWindows.UsualSteamFolders);

    private readonly Dictionary<(uint Volume, ulong Folder), string> _libraries;
    private readonly List<ScanDiagnostic> _unreadable;

    private SteamLibraries(Dictionary<(uint Volume, ulong Folder), string> libraries, List<ScanDiagnostic> unreadable)
    {
        _libraries = libraries;
        _unreadable = unreadable;
    }

    public static SteamLibraries OfThisUser(IEnumerable<string> alsoSteamRoots) =>
        Read([.. SteamLocatorWindows.RegisteredSteamRoots(), .. _usualFolders.Value, .. alsoSteamRoots]);

    internal static SteamLibraries Of(IEnumerable<string> steamRoots) => Read(steamRoots);

    public static IReadOnlyList<string> PrivateDataFolders(IEnumerable<string> steamRoots) =>
        [.. steamRoots.SelectMany(root => new[] { Path.Join(root, "config"), Path.Join(root, "userdata") }).Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    public static IReadOnlyList<string> PrivateDataFoldersOfThisUser() => PrivateDataFolders(SteamLocatorWindows.RegisteredSteamRoots());

    private static SteamLibraries Read(IEnumerable<string> steamRoots)
    {
        var unreadable = new List<ScanDiagnostic>();
        var libraries = new Dictionary<(uint Volume, ulong Folder), string>();
        foreach (var library in SteamLocatorWindows.Libraries(steamRoots, unreadable).Where(Directory.Exists))
        {
            if (IdentityOf(library) is { } identity)
            {
                libraries.TryAdd(identity, library);
            }
            else
            {
                unreadable.Add(new ScanDiagnostic(library, "No se pudo abrir para identificarla."));
            }
        }

        return new SteamLibraries(libraries, unreadable);
    }

    public (SteamListing Listing, string Detail) Locate(string folder)
    {
        foreach (var candidate in Candidates(Path.GetFullPath(folder)))
        {
            if (IdentityOf(candidate) is { } identity && _libraries.TryGetValue(identity, out var library))
            {
                return (SteamListing.Listed, library);
            }
        }

        return _unreadable.Count == 0
            ? (SteamListing.Unlisted, "")
            : (SteamListing.Unknown, string.Join(" ", _unreadable.Select(diagnostic => $"«{diagnostic.Path}»: {diagnostic.Reason}")));
    }

    private static IEnumerable<string> Candidates(string folder)
    {
        string? deepest = null;
        for (var current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            deepest ??= Path.Exists(current) ? current : null;
            yield return current;
        }

        if (deepest is not null && FinalPathOf(deepest) is { } final)
        {
            for (var current = final; current is not null; current = Path.GetDirectoryName(current))
            {
                yield return current;
            }
        }
    }

    private static (uint Volume, ulong Folder)? IdentityOf(string path)
    {
        try
        {
            using var handle = Native.FileSystem.Open(path, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open,
                Native.FileSystem.BackupSemantics);
            var information = Native.FileSystem.Query(handle);
            return (information.VolumeSerialNumber, information.FileIndex);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static string? FinalPathOf(string path)
    {
        try
        {
            using var handle = Native.FileSystem.Open(path, Native.FileSystem.ReadAttributes, Native.FileSystem.ShareAll, FileMode.Open,
                Native.FileSystem.BackupSemantics);
            return Native.FileSystem.FinalPath(handle);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
