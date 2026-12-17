using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using FrogLock.Core.Installations;
using FrogLock.Infrastructure.FileSystem;

namespace FrogLock.Infrastructure.Installations;

[SupportedOSPlatform("windows")]
internal sealed class GameProcessProbeWindows(TimeProvider time) : IGameProcessProbe
{
    public static readonly string Executable = Path.Combine("game", "bin", "win64", "deadlock.exe");

    public static readonly TimeSpan StartupWindow = TimeSpan.FromSeconds(90);

    private static readonly GameRunState[] _precedence = [GameRunState.Running, GameRunState.Starting, GameRunState.Unknown];

    public GameRunState Probe(GameInstallation installation)
    {
        var candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Executable));
        try
        {
            if (candidates.Length == 0)
            {
                return GameRunState.Closed;
            }

            FileIdentity game;
            try
            {
                game = FileIdentity.Of(Path.Combine(installation.Root, Executable));
            }
            catch (Win32Exception)
            {
                return GameRunState.Unknown;
            }

            var seen = candidates.Select(process => Observe(process, game)).OfType<GameRunState>().ToHashSet();
            return _precedence.FirstOrDefault(seen.Contains, GameRunState.Closed);
        }
        finally
        {
            foreach (var process in candidates)
            {
                process.Dispose();
            }
        }
    }

    private GameRunState? Observe(Process process, FileIdentity game)
    {
        try
        {
            if (Native.ProcessImage.Of(process.Id) is not { } image)
            {
                return null;
            }

            var identity = FileIdentity.Of(image);
            if (identity.VolumeSerial != game.VolumeSerial || identity.FileId != game.FileId)
            {
                return null;
            }

            var age = time.GetUtcNow() - new DateTimeOffset(process.StartTime);
            return process.MainWindowHandle != 0 || age >= StartupWindow ? GameRunState.Running : GameRunState.Starting;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return GameRunState.Unknown;
        }
    }
}
