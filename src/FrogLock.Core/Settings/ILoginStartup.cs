namespace FrogLock.Core.Settings;

public interface ILoginStartup
{
    LoginStartupState Read();

    void Change(bool enabled);
}

public enum LoginStartupState
{
    Off,
    On,

    BlockedBySystem,
}
