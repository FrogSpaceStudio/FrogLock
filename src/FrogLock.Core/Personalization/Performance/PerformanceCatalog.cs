using System.Globalization;
using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Core.Personalization.Performance;

public static class PerformanceCatalog
{
    private static readonly Dictionary<string, ConVarFact> _facts =
        PerformanceCatalogData.Facts.ToDictionary(fact => fact.Name, StringComparer.OrdinalIgnoreCase);

    public static int GameVersion => PerformanceCatalogData.GameVersion;

    public static IReadOnlyList<PerformanceConfig> Configs => PerformanceCatalogData.Configs;

    public static ConVarFact? Find(string name) => _facts.GetValueOrDefault(name);

    public static PerformanceConfig? FindConfig(string id) => Configs.FirstOrDefault(config => config.Id == id);
}

public sealed record PerformanceConfig(
    string Id,
    string Name,
    string Author,
    string Repository,
    string Commit,
    string Path,
    string License,
    int Level,
    IReadOnlyList<ConVarSetting> Values,
    int EngineLines)
{
    public Uri Link { get; } = new($"https://github.com/{Repository}/blob/{Commit}/{string.Join('/', Path.Split('/').Select(Uri.EscapeDataString))}");
}

public sealed record ConVarFact(
    string Name,
    ConVarKind Kind,
    string? Stock,
    decimal? Min,
    decimal? Max,
    ConVarStatus Status,
    int? IgnoredSince,
    ConVarClass Class,
    ConVarCategory Category)
{
    public bool IsStock(string? value) => Stock is not null && IsSame(value, Stock);

    public bool Reads(string value) => Kind is ConVarKind.Switch or ConVarKind.Number && NumberOf(value) is not null;

    public bool IsSame(string? value, string? other) =>
        string.Equals(value, other, StringComparison.Ordinal)
        || (Kind is ConVarKind.Switch or ConVarKind.Number && NumberOf(value) is { } number && number == NumberOf(other));

    internal decimal? NumberOf(string? value) =>
        Kind == ConVarKind.Switch && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? 1
        : Kind == ConVarKind.Switch && string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) ? 0
        : decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number
        : null;
}

public enum ConVarKind
{
    Switch,
    Number,
    Text,

    Vector,

    Unknown,
}

public enum ConVarStatus
{
    Active,

    Ignored,

    Gone,
}

public enum ConVarClass
{
    Performance,

    Camera,

    Vision,

    Development,
}

public enum ConVarCategory
{
    Shadows,
    Lighting,
    Effects,
    Textures,
    World,
    Characters,
    Interface,
    Sound,
    Network,
    Processor,
    Camera,
    Other,
}
