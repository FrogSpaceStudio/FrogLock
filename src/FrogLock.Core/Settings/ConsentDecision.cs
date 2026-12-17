namespace FrogLock.Core.Settings;

public enum DataFlow
{
    GameBananaCatalog,

    GameBananaDownloads,

    GameBananaImages,
}

public sealed record ConsentDecision(DataFlow Flow, bool Granted, DateTimeOffset DecidedAt);
