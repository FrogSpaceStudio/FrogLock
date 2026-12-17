namespace FrogLock.Core.Installations;

public interface IGameProcessProbe
{
    GameRunState Probe(GameInstallation installation);
}
