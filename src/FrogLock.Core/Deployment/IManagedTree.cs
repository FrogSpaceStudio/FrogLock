using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment;

public interface IManagedTree
{
    string ManagedRoot { get; }

    BaseState Observe(string build);

    long AvailableBytes();

    FileIdentity Prepare(Guid operation, FileStep preparation);

    void KeepGameInfoCopy(ReadOnlyMemory<byte> content);

    FileIdentity StageGameInfo(Guid operation, StepPath path, ReadOnlyMemory<byte> content);

    string Sha256Of(Guid operation, StepPath path);

    FileIdentity? IdentityOf(Guid operation, StepPath path);

    IReadOnlyList<ObservedFile> List(Guid operation, PathArea area);

    IReadOnlyList<ObservedFile> ListOutside(string folder);

    ForeignContent.CopiedOut CopyOut(StepPath from, string destinationFolder, FileIdentity expected);

    Task<RecycledOriginal> RecycleOriginalAsync(string path, Func<Sha256, Task<bool>> isStored, CancellationToken cancellationToken);

    Task<RecycledOriginal> RecycleShownAsync(ShownFile file, CancellationToken cancellationToken);

    ManagedManifest? ReadManifest();

    byte[]? Read(Guid operation, StepPath path);

    byte[]? ReadGameInfoCopy(string sha256);

    void Move(Guid operation, FileStep move);

    DisplacedGameInfo ReplaceGameInfo(Guid operation, StepPath replacement, StepPath backup, StepPath setAside, string expectedSha256);

    void RestoreGameInfo(Guid operation, StepPath from);

    void ReplaceManifest(ManagedManifest manifest);

    bool DeleteIfUnchanged(Guid operation, StepPath path, FileIdentity identity);

    void RemoveEmptyFolders(Guid operation);
}

public sealed record RecycledOriginal(OriginalFate Fate, long Size);

public enum OriginalFate
{
    Recycled,

    Gone,

    Kept,
}

public sealed record DisplacedGameInfo(string Sha256, FileIdentity Identity, bool AsExpected);

public static class GameInfoFiles
{
    public static StepPath Current { get; } = new(PathArea.Game, "gameinfo.gi");

    public static StepPath Staged { get; } = new(PathArea.Staging, "gameinfo/new.gi");

    public static StepPath Displaced { get; } = new(PathArea.Staging, "gameinfo/displaced.gi");

    public static StepPath SetAside { get; } = new(PathArea.Recovered, "gameinfo.gi");

    public static StepPath Restored { get; } = new(PathArea.Staging, "gameinfo/restore.gi");

    public static StepPath Undone { get; } = new(PathArea.Staging, "gameinfo/undone.gi");

    public static StepPath SetAsideOnRecovery { get; } = new(PathArea.Recovered, "gameinfo-recovery.gi");
}
