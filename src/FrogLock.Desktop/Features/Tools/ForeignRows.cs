using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Library;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Tools;

public enum ForeignKind
{
    InFrogLockFolder,

    ChangedOutside,

    OtherManager,

    OtherLibrary,
}

public enum KindFilter
{
    All,
    FrogLockFolders,
    OtherManagers,
    OtherLibrary,
}

public enum MountFilter
{
    All,
    Mounted,
    NotMounted,
}

public sealed record KindChoice(KindFilter Value, string Text);

public sealed record MountChoice(MountFilter Value, string Text);

public sealed record RowFile(string Path, string FullPath, long Size, string? Refusal);

public sealed record ForeignRow(ForeignKind Kind, string Path, long Size, int Vpks, bool Mounted, string Load, string Why, IReadOnlyList<RowFile> Files)
{
    public static string StillLoads => Strings.Tools_ThisVPKStillLoadsEven;

    public string KindText => Kind switch
    {
        ForeignKind.InFrogLockFolder => Vpks > 0 ? Strings.Tools_VPKInAFrogLockFolder : Strings.Tools_FileInAFrogLockFolder,
        ForeignKind.ChangedOutside => Strings.Tools_ChangedFrogLockFile,
        ForeignKind.OtherManager => Strings.Tools_AnotherManagersFolder,
        _ => Strings.Tools_FromAnotherFrogLockLibrary,
    };

    public StatusKind Status => Kind switch
    {
        ForeignKind.InFrogLockFolder => StatusKind.Failed,
        ForeignKind.ChangedOutside => StatusKind.ChangedOutside,
        ForeignKind.OtherLibrary => StatusKind.MissingContent,
        _ => Mounted ? StatusKind.Pending : StatusKind.Unmounted,
    };

    public string StatusText => Kind switch
    {
        ForeignKind.InFrogLockFolder => Strings.Tools_BlocksApply,
        ForeignKind.ChangedOutside => Strings.Common_ChangedOutside,
        ForeignKind.OtherLibrary => Strings.Tools_NoCopyHere,
        _ => Mounted ? Strings.Tools_Loaded : Strings.Common_Unmounted,
    };

    public string SizeText => Formats.Size(Size);

    public string VpksText => Localized.Format(Strings.Tools_VPK, Vpks);

    public bool IsFolder => Kind == ForeignKind.OtherManager;

    public string SizeAndVpks => IsFolder ? $"{SizeText} · {VpksText}" : SizeText;

    public IReadOnlyList<RowFile> Adoptable => [.. Files.Where(file => file.Refusal is null)];

    public bool MovesOut => Kind is ForeignKind.InFrogLockFolder or ForeignKind.ChangedOutside;

    public bool HasFiles => Files.Count > 0;

    public bool ShowsStillLoads => Mounted && Vpks > 0 && Kind is ForeignKind.InFrogLockFolder or ForeignKind.OtherManager;

    public string AccessibleName => $"{Path}, {KindText}, {StatusText}, {SizeAndVpks}, {Load}";
}

public static class ForeignRows
{
    public static IReadOnlyList<KindChoice> KindOptions =>
    [
        new(KindFilter.All, Strings.Common_All),
        new(KindFilter.FrogLockFolders, Strings.Tools_InFrogLockFolders),
        new(KindFilter.OtherManagers, Strings.Tools_OtherManagersFolders),
        new(KindFilter.OtherLibrary, Strings.Tools_FromAnotherLibrary),
    ];

    public static IReadOnlyList<MountChoice> MountOptions =>
    [
        new(MountFilter.All, Strings.Common_All),
        new(MountFilter.Mounted, Strings.Tools_Loaded2),
        new(MountFilter.NotMounted, Strings.Common_Unmounted),
    ];

    public static IReadOnlyList<ForeignRow> From(BaseState observed, IReadOnlyList<ForeignFolder> folders, MountCheck? mounts, string citadel)
    {
        ArgumentNullException.ThrowIfNull(observed);
        ArgumentNullException.ThrowIfNull(folders);
        var rows = new List<ForeignRow>();
        var mountedFolders = (mounts?.Mounted ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = observed.Files.ToLookup(file => FolderOf(file.Path), file => System.IO.Path.GetFileName(file.Path), StringComparer.Ordinal);

        foreach (var file in ScanForeignContent.Execute(observed))
        {
            var folder = file.Path[..file.Path.IndexOf('/', StringComparison.Ordinal)];
            var mounted = mountedFolders.Contains(folder);
            rows.Add(new ForeignRow(ForeignKind.InFrogLockFolder, file.Path, file.Identity.Size, IsVpk(file.Path) ? 1 : 0, mounted,
                mounted ? Localized.Format(Strings.Tools_LoadedWith, folder) : Localized.Format(Strings.Tools_UnmountedIsNotInGameinfogi, folder),
                Localized.Format(Strings.Tools_FrogLockDidNotPlaceIt, (mounted ? Strings.Tools_TheGameLoadsItAs : "")).TrimEnd(),
                [Candidate(file, citadel, names[FolderOf(file.Path)])]));
        }

        var published = (observed.Manifest?.Files ?? []).ToDictionary(entry => entry.Path, entry => entry.Identity, StringComparer.Ordinal);
        foreach (var file in observed.Files.Where(file => published.TryGetValue(file.Path, out var identity) && identity != file.Identity))
        {
            var folder = file.Path[..file.Path.IndexOf('/', StringComparison.Ordinal)];
            var mounted = mountedFolders.Contains(folder);
            rows.Add(new ForeignRow(ForeignKind.ChangedOutside, file.Path, file.Identity.Size, IsVpk(file.Path) ? 1 : 0, mounted,
                mounted ? Localized.Format(Strings.Tools_LoadedWith, folder) : Localized.Format(Strings.Tools_UnmountedIsNotInGameinfogi, folder),
                Strings.Tools_FrogLockPlacedItAndItChanged,
                [Candidate(file, citadel, names[FolderOf(file.Path)])]));
        }

        foreach (var folder in folders)
        {
            var top = folder.Files.Where(file => FolderOf(file.Path) == folder.Folder).ToList();
            var siblings = top.Select(file => System.IO.Path.GetFileName(file.Path)).ToList();
            var line = folder.Mount?.Entry.Line;
            rows.Add(new ForeignRow(ForeignKind.OtherManager, folder.Folder ?? folder.Mount!.Entry.Value, folder.Files.Sum(file => file.Identity.Size),
                top.Count(file => IsVpk(file.Path) && AdoptForeignFiles.RefusalOf(System.IO.Path.GetFileName(file.Path), []) is null), folder.Mount is not null,
                folder.Mount switch
                {
                    null => Strings.Tools_UnmountedNoGameinfogiEntryLoads,
                    { LoadsBeforeManaged: true } => Strings.Tools_LoadedBeforeFrogLocksItsFiles,
                    { LoadsBeforeManaged: false } => Strings.Tools_LoadedAfterFrogLocks,
                    _ => Strings.Tools_LoadedUnknownWhetherBeforeOr,
                },
                folder.Folder is null
                    ? Localized.Format(Strings.Tools_LineOfGameinfogiMountsIt, line)
                    : Localized.Format(Strings.Tools_FrogLockNeverWritesToIt, (line is { } at ? Localized.Format(Strings.Tools_LineOfGameinfogiMountsItFrom, at) : Strings.Tools_LooseModsAndOtherManagers)),
                [.. top.Where(file => IsVpk(file.Path)).Select(file => Candidate(file, citadel, siblings))]));
        }

        if (mounts is { Status: MountStatus.OtherLibrary })
        {
            var sizes = observed.Files.ToDictionary(file => file.Path, file => file.Identity.Size, StringComparer.Ordinal);
            foreach (var path in mounts.NotInLibrary)
            {
                var folder = FolderOf(path);
                var size = sizes.GetValueOrDefault(path);
                rows.Add(new ForeignRow(ForeignKind.OtherLibrary, path, size, IsVpk(path) ? 1 : 0, mountedFolders.Contains(folder),
                    mountedFolders.Contains(folder) ? Localized.Format(Strings.Tools_LoadedWith, folder) : Localized.Format(Strings.Tools_UnmountedIsNotInGameinfogi, folder),
                    Strings.Tools_AnotherFrogLockLibraryPlacedIt,
                    [new RowFile(path, Full(citadel, path), size, AdoptForeignFiles.RefusalOf(System.IO.Path.GetFileName(path), names[folder]))]));
            }
        }

        return rows;
    }

    public static bool Matches(ForeignRow row, KindFilter kind, MountFilter mount)
    {
        ArgumentNullException.ThrowIfNull(row);
        var kindMatches = kind switch
        {
            KindFilter.FrogLockFolders => row.MovesOut,
            KindFilter.OtherManagers => row.Kind == ForeignKind.OtherManager,
            KindFilter.OtherLibrary => row.Kind == ForeignKind.OtherLibrary,
            _ => true,
        };
        return kindMatches && mount switch
        {
            MountFilter.Mounted => row.Mounted,
            MountFilter.NotMounted => !row.Mounted,
            _ => true,
        };
    }

    private static RowFile Candidate(ObservedFile file, string citadel, IEnumerable<string> siblings) =>
        new(file.Path, Full(citadel, file.Path), file.Identity.Size, AdoptForeignFiles.RefusalOf(System.IO.Path.GetFileName(file.Path), siblings));

    private static string Full(string citadel, string path) => System.IO.Path.GetFullPath(System.IO.Path.Join(citadel, path));

    private static string FolderOf(string path) => path.LastIndexOf('/') is var slash and > 0 ? path[..slash] : "";

    private static bool IsVpk(string path) => path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase);
}
