using FrogLock.Core.Common;

namespace FrogLock.Core.Settings;

public sealed class UpdateSetting(ISettingsStore store, IWriteBatch writes, CurrentSettings current, TimeProvider time)
{
    public async Task ExecuteAsync<T>(Setting<T> setting, T value, CancellationToken cancellationToken)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(setting);
        var stored = setting.Format(value);
        if (setting.RequiresRestart)
        {
            cancellationToken.ThrowIfCancellationRequested();
            store.SaveForRestart(setting.Key, stored);
        }
        else
        {
            await writes.ExecuteAsync(batch => store.Save(batch, setting.Key, stored, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        }

        current.Remember(setting, stored);
    }
}
