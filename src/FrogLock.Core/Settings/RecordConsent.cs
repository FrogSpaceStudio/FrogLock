using FrogLock.Core.Common;

namespace FrogLock.Core.Settings;

public sealed class RecordConsent(ISettingsStore store, IWriteBatch writes, CurrentSettings current, TimeProvider time)
{
    public async Task<ConsentDecision> ExecuteAsync(DataFlow flow, bool granted, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(flow))
        {
            throw new ArgumentOutOfRangeException(nameof(flow), flow, "No es un flujo de datos conocido. No se ha guardado nada.");
        }

        var decision = new ConsentDecision(flow, granted, DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds()));
        await writes.ExecuteAsync(batch => store.Save(batch, decision), cancellationToken).ConfigureAwait(false);
        current.Remember(decision);
        return decision;
    }
}
