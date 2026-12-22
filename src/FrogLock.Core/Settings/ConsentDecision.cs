namespace FrogLock.Core.Settings;

public enum DataFlow
{
    GameBananaCatalog,

    GameBananaDownloads,

    GameBananaImages,

    AppUpdates,

    DeadlockApiStats,
}

public sealed record ConsentDecision(DataFlow Flow, bool Granted, DateTimeOffset DecidedAt);
