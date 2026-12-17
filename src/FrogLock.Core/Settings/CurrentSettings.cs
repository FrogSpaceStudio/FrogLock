namespace FrogLock.Core.Settings;

public sealed class CurrentSettings
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _atStartup;
    private readonly Dictionary<string, string> _startupSaved;
    private readonly Dictionary<string, string> _library;
    private readonly Dictionary<DataFlow, ConsentDecision> _consents;

    public CurrentSettings(SavedSettings saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        _atStartup = new Dictionary<string, string>(saved.Startup, StringComparer.Ordinal);
        _startupSaved = new Dictionary<string, string>(saved.Startup, StringComparer.Ordinal);
        _library = new Dictionary<string, string>(saved.Library, StringComparer.Ordinal);
        _consents = saved.Consents.ToDictionary(decision => decision.Flow);
    }

    public T Get<T>(Setting<T> setting)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(setting);
        lock (_lock)
        {
            return setting.Parse((setting.RequiresRestart ? _atStartup : _library).GetValueOrDefault(setting.Key));
        }
    }

    public T Saved<T>(Setting<T> setting)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(setting);
        lock (_lock)
        {
            return setting.Parse((setting.RequiresRestart ? _startupSaved : _library).GetValueOrDefault(setting.Key));
        }
    }

    public ConsentDecision? Consent(DataFlow flow)
    {
        lock (_lock)
        {
            return _consents.GetValueOrDefault(flow);
        }
    }

    public bool Allows(DataFlow flow) => Consent(flow) is not { Granted: false };

    internal void Remember<T>(Setting<T> setting, string stored)
        where T : notnull
    {
        lock (_lock)
        {
            (setting.RequiresRestart ? _startupSaved : _library)[setting.Key] = stored;
        }
    }

    internal void Remember(ConsentDecision decision)
    {
        lock (_lock)
        {
            _consents[decision.Flow] = decision;
        }
    }
}
