using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Preview;

public sealed record SoundOptions(Func<Failure?> Blocked);

public sealed class PrepareSound(ISoundSource source, ISoundWorker worker, IInspectionStore inspections, IWriteBatch writes, SoundOptions options)
{
    public Failure? Blocked() => options.Blocked()
        ?? (inspections.LatestIsolationCheck()?.Availability == IsolationAvailability.Available
            ? null
            : new Failure(FailureCode.SoundsNeedIsolation));

    public async Task<SoundClip> ExecuteAsync(Uri sound, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sound);
        if (Blocked() is { } blocked)
        {
            throw new FailureException(blocked);
        }

        var encoded = await source.FetchAsync(sound, cancellationToken).ConfigureAwait(false);
        try
        {
            return await IsolationGate.RunAsync(inspections, writes, () => worker.DecodeAsync(encoded, cancellationToken)).ConfigureAwait(false);
        }
        catch (WorkerFailedException exception)
        {
            throw new FailureException(new Failure(FailureCode.SoundNotReadable), exception);
        }
        catch (IsolationUnavailableException exception)
        {
            throw new FailureException(new Failure(FailureCode.SoundsNeedIsolation), exception);
        }
    }
}
