using FrogLock.Core.Installations;

namespace FrogLock.Core.Launch;

public sealed class ApplyWhenGameCloses(TimeProvider time)
{
    internal static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);

    public async Task<T> ExecuteAsync<T>(Func<GameRunState> probeGame, Func<CancellationToken, Task<T>> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probeGame);
        ArgumentNullException.ThrowIfNull(apply);
        while (probeGame() != GameRunState.Closed)
        {
            await Task.Delay(Poll, time, cancellationToken).ConfigureAwait(false);
        }

        return await apply(cancellationToken).ConfigureAwait(false);
    }
}
