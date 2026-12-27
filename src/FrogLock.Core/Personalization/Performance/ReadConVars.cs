using System.Security.Cryptography;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Personalization.Autoexec;

namespace FrogLock.Core.Personalization.Performance;

public sealed class ReadConVars(
    IConVarStore store, IPerformanceStore configs, IConfigFiles files, Func<string, PerformanceConfig?> find, Func<int?> gameVersion)
{
    public ConVarsReading Execute(Guid installationId)
    {
        var content = files.Read(ConfigFile.GameInfo);
        var chosen = ChosenConVars.Of(store.All(installationId), configs.Find(installationId));
        var config = chosen.Performance.Config;
        return ReadingOf(content, chosen) with
        {
            Settings = chosen.Settings,
            Sha256 = content is { Exists: true, IsLink: false, TooLarge: false } ? Convert.ToHexStringLower(SHA256.HashData(content.Bytes.Span)) : null,
            Config = config,
            HasAppliedBefore = chosen.Performance.HasAppliedBefore,
            CatalogChanges = config is not null && find(config.Id) is { } today ? config.ChangesTo(today) : [],
            GameVersion = gameVersion(),
        };
    }

    private static ConVarsReading ReadingOf(ConfigFileContent content, ChosenConVars chosen)
    {
        if (!ConVarsBlock.TryRead(content, out var document, out var rejection))
        {
            return new ConVarsReading(rejection, chosen.FieldOfView, ConVarsBlockState.None, null, null, new HashSet<ConVarsOwner>(), null);
        }

        var block = new ConVarsBlock(document, chosen);
        var adoptable = block.Adoptable();
        return new ConVarsReading(null, chosen.FieldOfView, block.State, adoptable?.FieldOfView, block.ByHand, document.OtherManagers, null)
        {
            ConfigByHand = block.ConfigByHand,
            IsPending = block.IsPending,
            UnknownFieldOfView = block.UnknownFieldOfView,
            WrittenFieldOfView = block.WrittenFieldOfView,
            IsConfigWritten = block.IsConfigWritten,
            IsOwnWritten = block.IsOwnWritten,
            AdoptableSettings = adoptable?.Settings ?? [],
            UnknownSettings = block.UnknownSettings(),
            StaysEdited = block.StaysEdited,
            Outside = block.Outside,
            Replaced = block.Replaced,
            CanReplaceByHand = block.CanReplaceByHand,
            Written = document.Block?.Settings ?? [],
        };
    }
}

public sealed record ConVarsReading(
    ConVarsRejection? Rejection,
    ConVarChoice? FieldOfView,
    ConVarsBlockState Block,
    ConVarChoice? Adoptable,
    ConVarEntry? ByHand,
    IReadOnlySet<ConVarsOwner> OtherManagers,
    string? Sha256)
{
    public bool IsSetElsewhere => ByHand is not null || OtherManagers.Count > 0;

    public ConVarEntry? Replaced { get; init; }

    public bool CanReplaceByHand { get; init; }

    public string? LineToReplace => CanReplaceByHand ? ByHand?.Value : Replaced?.Value;

    public IReadOnlyList<ConVarChoice> Settings { get; init; } = [];

    public IReadOnlyList<ConVarChoice> AdoptableSettings { get; init; } = [];

    public IReadOnlyList<ConVarChoice> UnknownSettings { get; init; } = [];

    public bool StaysEdited { get; init; }

    public bool HasOwn => FieldOfView is { IsOn: true } || Settings.Any(setting => setting.IsOn);

    public ChosenConfig? Config { get; init; }

    public bool HasAppliedBefore { get; init; }

    public IReadOnlyList<ConVarEntry> ConfigByHand { get; init; } = [];

    public IReadOnlyList<ConVarChange> CatalogChanges { get; init; } = [];

    public int? GameVersion { get; init; }

    public bool IsPending { get; init; }

    public string? UnknownFieldOfView { get; init; }

    public string? WrittenFieldOfView { get; init; }

    public bool IsConfigWritten { get; init; }

    public bool IsOwnWritten { get; init; }

    public bool IsFieldOfViewWritten => Replaced is null && WrittenFieldOfView == (FieldOfView is { IsOn: true } chosen ? chosen.Value : null);

    public ConVarChoice? OwnOf(string name) => FieldOfView is not null && ConVarsBlock.IsFieldOfView(name) ? FieldOfView
        : Settings.FirstOrDefault(setting => string.Equals(setting.Name, name, StringComparison.OrdinalIgnoreCase));

    internal IReadOnlyList<ConVarEntry> Outside { get; init; } = [];

    internal IReadOnlyList<ConVarSetting> Written { get; init; } = [];

    public ConVarEntry? LineOf(string name) => ConVarsBlock.Somebodys([.. Outside.Where(entry => !IsTheGames(entry))], [name], own: null) is [var entry] ? entry : null;

    public bool IsWritten(string name, string value) =>
        Written.LastOrDefault(setting => string.Equals(setting.Name, name, StringComparison.OrdinalIgnoreCase)) is { } setting
        && (PerformanceCatalog.Find(name)?.IsSame(setting.Value, value) ?? setting.Value == value);

    public IReadOnlyList<ConVarEntry> ByHandIn(PerformanceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return ConVarsBlock.Somebodys(Outside, [.. ChosenConfig.Of(config).Values.Select(value => value.Name)], own: null);
    }

    private static bool IsTheGames(ConVarEntry entry) => entry.Owner == ConVarsOwner.File && PerformanceCatalog.Find(entry.Name) is null
        && (entry.Value is null || (AutoexecCatalog.Find(entry.Name) is { Stock: { } stock } command && AutoexecValues.Normalize(command, entry.Value) == stock));
}

public enum ConVarsBlockState
{
    None,

    InPlace,

    Pending,

    Edited,
}
