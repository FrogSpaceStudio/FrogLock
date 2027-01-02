using FrogLock.Core.Common;
using FrogLock.Core.Library;
using FrogLock.Core.Migration;

namespace FrogLock.Desktop.Features.Settings;

public sealed record DownloadedMods(OwnMods Own, OtherMods? Others, OthersUnseen? Unseen = null)
{
    public string? Installation { get; init; }
}

public enum OthersUnseen
{
    NoInstallation,

    NoIsolation,

    NotReadable,
}

public enum OthersBlock
{
    None,

    GameNotClosed,

    NotAllowed,
}

public sealed record ModsToRemove(IReadOnlyList<OwnMod> Own, bool Leftovers, IReadOnlyList<OtherMod> Others)
{
    public int Count => Own.Count + Others.Count;

    public string? Installation { get; init; }
}

public sealed record ModRemoval(ModsToRemove What)
{
    public bool IsRunning { get; init; } = true;

    public int Done { get; init; }

    public int Removed { get; init; }

    public long FreedBytes { get; init; }

    public long WaitingBytes { get; init; }

    public long RecycledBytes { get; init; }

    public int KeptFiles { get; init; }

    public bool Stopped { get; init; }

    public Failure? Failure { get; init; }
}
