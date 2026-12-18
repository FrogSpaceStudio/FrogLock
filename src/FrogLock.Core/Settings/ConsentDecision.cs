namespace FrogLock.Core.Settings;

public enum DataFlow
{
    GameBananaCatalog,

    GameBananaDownloads,

    GameBananaImages,

    AppUpdates,
}

public sealed record ConsentDecision(DataFlow Flow, bool Granted, DateTimeOffset DecidedAt);
