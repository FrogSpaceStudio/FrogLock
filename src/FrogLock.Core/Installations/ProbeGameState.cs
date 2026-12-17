namespace FrogLock.Core.Installations;

public sealed class ProbeGameState(IGameProcessProbe processes, ISteamLocator steam)
{
    public GameRunState Execute(GameInstallation installation)
    {
        var game = processes.Probe(installation);
        if (game is GameRunState.Running or GameRunState.Starting)
        {
            return game;
        }

        return steam.ReadAppState(installation) switch
        {
            SteamAppState.Updating => GameRunState.SteamUpdating,
            SteamAppState.Idle when game == GameRunState.Closed => GameRunState.Closed,
            _ => GameRunState.Unknown,
        };
    }
}
