using FrogLock.Core.Common;

namespace FrogLock.Core.Settings;

public interface ISettingsStore
{
    SavedSettings Load();

    void Save(WriteTransaction batch, string key, string value, DateTimeOffset savedAt);

    void SaveForRestart(string key, string value);

    void Save(WriteTransaction batch, ConsentDecision decision);
}

public sealed record SavedSettings(
    IReadOnlyDictionary<string, string> Startup,
    IReadOnlyDictionary<string, string> Library,
    IReadOnlyList<ConsentDecision> Consents);
