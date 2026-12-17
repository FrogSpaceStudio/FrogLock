using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Installations;

namespace FrogLock.Infrastructure.Installations;

[SupportedOSPlatform("windows")]
internal sealed class GameFolderProbeWindows : IGameFolderProbe
{
    private readonly IEnumerable<string> _alsoSteamRoots;

    public GameFolderProbeWindows()
        : this([])
    {
    }

    internal GameFolderProbeWindows(IEnumerable<string> alsoSteamRoots) => _alsoSteamRoots = alsoSteamRoots;

    public GameFolder Probe(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Path.IsPathFullyQualified(folder))
        {
            return new GameFolderRejected(folder, CapabilityReason.FolderNotFullPath);
        }

        var chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (RootOf(chosen) is not { } root)
        {
            return new GameFolderRejected(chosen, CapabilityReason.DeadlockNotFound, chosen);
        }

        var managed = Path.Join(root, "game", "citadel");
        if (ReadGameInfo(Path.Join(managed, "gameinfo.gi")) is not { } bytes)
        {
            return new GameFolderRejected(root, CapabilityReason.GameInfoNotRegularFile);
        }

        if (!GameInfoDocument.TryParse(bytes, out var document, out var unreadable))
        {
            return new GameFolderRejected(root, CapabilityReason.GameInfoUnreadable) { Cause = unreadable.Detail };
        }

        if (OwnerOf(root) is not { } installation)
        {
            return new GameFolderRejected(root, CapabilityReason.OutsideSteamLibrary);
        }

        var listing = SteamLibraries.OfThisUser(_alsoSteamRoots).Locate(managed).Listing;

        return GameInfoPatcher.Shipped.TryApply(document, [SlotAllocator.SlotOf(Layer.Profile, 0).FolderName], out var patch, out var rejection)
            ? new GameFolderFound(installation, managed, patch.UnverifiedShape ? GameInfoShape.Unverified : GameInfoShape.Verified, patch.ShapeFingerprint, listing)
            : new GameFolderFound(installation, managed, GameInfoShape.Unrecognized, $"{rejection.Kind}:{rejection.Line}", listing) { Rejection = rejection.Detail };
    }

    private static string? RootOf(string chosen)
    {
        var parent = Path.GetDirectoryName(chosen);
        var candidates = new List<string> { chosen };
        if (IsNamed(chosen, "game") && parent is not null)
        {
            candidates.Add(parent);
        }
        else if (IsNamed(chosen, "citadel") && parent is not null && IsNamed(parent, "game") && Path.GetDirectoryName(parent) is { } grandparent)
        {
            candidates.Add(grandparent);
        }

        return candidates.FirstOrDefault(candidate => File.Exists(Path.Join(candidate, "game", "citadel", "gameinfo.gi")));
    }

    private static byte[]? ReadGameInfo(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > GameInfoDocument.MaxBytes)
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[GameInfoDocument.MaxBytes + 1];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return read > GameInfoDocument.MaxBytes ? null : buffer[..read];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static GameInstallation? OwnerOf(string root)
    {
        var common = Path.GetDirectoryName(root);
        var steamapps = common is null ? null : Path.GetDirectoryName(common);
        var library = steamapps is null ? null : Path.GetDirectoryName(steamapps);
        if (library is null || !IsNamed(common!, "common") || !IsNamed(steamapps!, "steamapps"))
        {
            return null;
        }

        try
        {
            var manifest = AppManifestReader.Read(AppManifestReader.PathIn(library));
            return string.Equals(manifest.InstallDir, Path.GetFileName(root), StringComparison.OrdinalIgnoreCase)
                ? new GameInstallation(root, SteamKind.Native, library, manifest.BuildId, SteamLocatorWindows.PhysicalId(root))
                : null;
        }
        catch (Exception exception) when (SteamLocatorWindows.IsUnreadable(exception))
        {
            return null;
        }
    }

    private static bool IsNamed(string path, string name) => string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase);
}
