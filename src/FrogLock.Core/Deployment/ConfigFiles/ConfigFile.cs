using FrogLock.Core.Deployment.Autoexec;
using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment.ConfigFiles;

public sealed class ConfigFile
{
    private ConfigFile(StepPath current, StepPath staged, StepPath displaced, int maxBytes)
    {
        Current = current;
        Staged = staged;
        Displaced = displaced;
        MaxBytes = maxBytes;
    }

    public static ConfigFile Autoexec { get; } = new(
        new(PathArea.Game, "cfg/autoexec.cfg"), new(PathArea.Staging, "autoexec/new.cfg"), new(PathArea.Recovered, "autoexec.cfg"), AutoexecDocument.MaxBytes);

    public static ConfigFile GameInfo { get; } = new(GameInfoFiles.Current, GameInfoFiles.Staged, GameInfoFiles.SetAside, GameInfoDocument.MaxBytes);

    public StepPath Current { get; }

    public StepPath Staged { get; }

    public StepPath Displaced { get; }

    public int MaxBytes { get; }

    public override string ToString() => Current.Path;
}
