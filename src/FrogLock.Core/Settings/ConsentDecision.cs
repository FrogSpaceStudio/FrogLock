namespace FrogLock.Core.Settings;

public enum DataFlow
{
    GameBananaCatalog,

    GameBananaDownloads,

    GameBananaImages,

    AppUpdates,

    DeadlockApiStats,

    GameBananaSounds,

    YouTubeVideos,
}

public sealed record ConsentDecision(DataFlow Flow, bool Granted, DateTimeOffset DecidedAt);
