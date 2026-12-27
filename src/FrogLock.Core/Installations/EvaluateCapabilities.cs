using System.ComponentModel;
using System.Globalization;
using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public sealed class EvaluateCapabilities(
    IGameFolderProbe folders,
    IFileSystemProbe fileSystems,
    ProbeGameState game,
    TimeProvider time,
    Func<RealInstallationWrites?>? realWrites = null,
    Func<RealInstallationWrites?>? configWrites = null)
{
    public InstallationCapabilities Execute(GameInstallation? installation) =>
        installation is null ? WithoutInstallation(time.GetUtcNow()) : Evaluate(folders.Probe(installation.Root));

    internal InstallationCapabilities Evaluate(GameFolder folder)
    {
        var now = time.GetUtcNow();
        if (folder is not GameFolderFound found)
        {
            var rejected = (GameFolderRejected)folder;
            return new InstallationCapabilities(
                Blocked(InstallationCapabilities.ApplyKey, CapabilityState.TemporarilyBlocked, rejected.Reason, rejected.Folder, now, rejected.Detail, rejected.Cause),
                Blocked(InstallationCapabilities.LaunchKey, CapabilityState.TemporarilyBlocked, rejected.Reason, rejected.Folder, now, rejected.Detail, rejected.Cause),
                null);
        }

        FileSystemProbeResult? fileSystem;
        string fileSystemEvidence;
        try
        {
            fileSystem = fileSystems.Probe(found.ManagedRoot);
            fileSystemEvidence = string.Create(CultureInfo.InvariantCulture,
                $"{fileSystem.FileSystem}{(fileSystem.IsNetworkDrive ? " en red" : "")}, escritura {(fileSystem.CanWrite ? "permitida" : "denegada")}, durabilidad {fileSystem.Durability}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            fileSystem = null;
            fileSystemEvidence = "sin comprobar: " + exception.Message;
        }

        var state = game.Execute(found.Installation);
        var evidence = string.Create(CultureInfo.InvariantCulture,
            $"{found.ManagedRoot}; Steam {found.Listing}; {fileSystemEvidence}; build {found.Installation.BuildId}; gameinfo.gi {found.GameInfo} ({found.Detail}); juego {state}");
        return new InstallationCapabilities(Apply(found, fileSystem, state, evidence, now), Launch(state, evidence, now), state)
        {
            Config = Config(found, fileSystem, evidence, now),
        };
    }

    private Capability Apply(GameFolderFound found, FileSystemProbeResult? fileSystem, GameRunState state, string evidence, DateTimeOffset now)
    {
        if (FirstApplyBlock(found, fileSystem, state) is { } block)
        {
            return Blocked(InstallationCapabilities.ApplyKey, block.State, block.Reason, evidence, now, block.Detail, block.Cause);
        }

        var warnings = (found.GameInfo == GameInfoShape.Unverified ? CapabilityWarnings.UnverifiedShape : CapabilityWarnings.None)
            | (state == GameRunState.Unknown ? CapabilityWarnings.GameStateUnknown : CapabilityWarnings.None);
        return new Capability(InstallationCapabilities.ApplyKey, CapabilityState.Available, CapabilityReason.None, evidence, now) { Warnings = warnings };
    }

    private Capability Config(GameFolderFound found, FileSystemProbeResult? fileSystem, string evidence, DateTimeOffset now) =>
        FirstWriteBlock(found, fileSystem, configWrites, WriteScope.Config) is { } block
            ? Blocked(InstallationCapabilities.ConfigKey, block.State, block.Reason, evidence, now, block.Detail)
            : new Capability(InstallationCapabilities.ConfigKey, CapabilityState.Available, CapabilityReason.None, evidence, now);

    private static (CapabilityState State, CapabilityReason Reason, string Detail)? FirstWriteBlock(
        GameFolderFound found, FileSystemProbeResult? fileSystem, Func<RealInstallationWrites?>? permission, WriteScope needed)
    {
        if (found.Listing != SteamListing.Unlisted && permission?.Invoke()?.Scope != needed)
        {
            return found.Listing == SteamListing.Listed
                ? (CapabilityState.PendingValidation, needed == WriteScope.Config ? CapabilityReason.ConfigPending : CapabilityReason.RealInstallationPending, "")
                : (CapabilityState.TemporarilyBlocked, CapabilityReason.SteamLibrariesUnknown, "");
        }

        if (fileSystem is null)
        {
            return (CapabilityState.TemporarilyBlocked, CapabilityReason.WriteCheckFailed, "");
        }

        if (!fileSystem.CanWrite)
        {
            return (CapabilityState.ReadOnly, CapabilityReason.FolderReadOnly, "");
        }

        return fileSystem.Durability == Durability.Limited
            ? (CapabilityState.Unsupported,
                fileSystem.IsNetworkDrive ? CapabilityReason.LimitedDurabilityNetworkDrive : CapabilityReason.LimitedDurability, fileSystem.FileSystem)
            : null;
    }

    private (CapabilityState State, CapabilityReason Reason, string Detail, Failure? Cause)? FirstApplyBlock(GameFolderFound found, FileSystemProbeResult? fileSystem, GameRunState state)
    {
        if (FirstWriteBlock(found, fileSystem, realWrites, WriteScope.Mods) is { } block)
        {
            return (block.State, block.Reason, block.Detail, null);
        }

        if (found.GameInfo == GameInfoShape.Unrecognized)
        {
            return (CapabilityState.TemporarilyBlocked, CapabilityReason.GameInfoUnrecognized, "", found.Rejection);
        }

        return state switch
        {
            GameRunState.Running or GameRunState.Starting => (CapabilityState.TemporarilyBlocked, CapabilityReason.GameRunning, "", null),
            GameRunState.SteamUpdating => (CapabilityState.TemporarilyBlocked, CapabilityReason.SteamUpdating, "", null),
            _ => null,
        };
    }

    private static Capability Launch(GameRunState state, string evidence, DateTimeOffset now) => state switch
    {
        GameRunState.Running or GameRunState.Starting =>
            Blocked(InstallationCapabilities.LaunchKey, CapabilityState.TemporarilyBlocked, CapabilityReason.GameRunning, evidence, now),
        GameRunState.SteamUpdating =>
            Blocked(InstallationCapabilities.LaunchKey, CapabilityState.TemporarilyBlocked, CapabilityReason.SteamUpdating, evidence, now),
        _ => new Capability(InstallationCapabilities.LaunchKey, CapabilityState.Available, CapabilityReason.None, evidence, now),
    };

    private static InstallationCapabilities WithoutInstallation(DateTimeOffset now) => new(
        Blocked(InstallationCapabilities.ApplyKey, CapabilityState.ReadOnly, CapabilityReason.NoInstallation, "sin instalación", now),
        Blocked(InstallationCapabilities.LaunchKey, CapabilityState.ReadOnly, CapabilityReason.NoInstallation, "sin instalación", now),
        null);

    private static Capability Blocked(string key, CapabilityState state, CapabilityReason reason, string evidence, DateTimeOffset now, string detail = "",
        Failure? cause = null) =>
        new(key, state, reason, evidence, now) { Detail = detail, Cause = cause };
}
