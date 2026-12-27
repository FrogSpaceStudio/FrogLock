using System.Diagnostics.CodeAnalysis;
using FrogLock.Core.Deployment.ConfigFiles;
using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Core.Personalization.Performance;

internal sealed record ChosenConVars(ConVarChoice? FieldOfView, IReadOnlyList<ConVarChoice> Settings, PerformanceChoice Performance)
{
    public static ChosenConVars Of(IReadOnlyList<ConVarChoice> stored, PerformanceChoice performance)
    {
        List<ConVarChoice> own = [.. EngineSettings.InBlockOrder(stored)];
        var fieldOfView = own is [.., var last] && ConVarsBlock.IsFieldOfView(last.Name) ? last : null;
        return new ChosenConVars(fieldOfView, [.. own.SkipLast(fieldOfView is null ? 0 : 1)], performance);
    }

    public IEnumerable<ConVarChoice> Own => FieldOfView is null ? Settings : Settings.Append(FieldOfView);
}

internal sealed class ConVarsBlock
{
    private readonly ConVarsDocument _document;
    private readonly ChosenConVars _chosen;

    private readonly List<ConVarSetting> _wanted;

    private readonly List<ConVarSetting> _own;

    private readonly IReadOnlyList<ConVarEntry> _settingsByHand;

    private readonly List<ConVarSetting> _writtenOwn;

    private readonly bool _isKnown;

    public ConVarsBlock(ConVarsDocument document, ChosenConVars chosen)
    {
        (_document, _chosen) = (document, chosen);
        var line = ReplaceableIn(document);
        Replaced = line is not null && line.Value == chosen.FieldOfView?.Replaces ? line : null;
        CanReplaceByHand = line is not null && Replaced is null;
        TakeOver = Replaced is null ? null : new ConVarSetting(FieldOfView.Name, Replaced.Value!);
        Outside = TakeOver is null ? document.Outside : Without(document.Outside, TakeOver);
        ByHand = Somebodys(Outside, [FieldOfView.Name], document.Block) is [var entry] ? entry : null;
        _settingsByHand = Somebodys(Outside, [.. chosen.Settings.Where(setting => setting.IsOn).Select(setting => setting.Name)], document.Block);
        _own = [.. chosen.Own.Where(choice => choice.IsOn).Select(choice => new ConVarSetting(choice.Name, choice.Value))];
        ConfigByHand = chosen.Performance.Config is { } config
            ? Somebodys(Outside, [.. config.Values.Select(value => value.Name)], document.Block) : [];

        var written = document.Block?.Settings ?? [];
        _isKnown = chosen.Performance.HasAppliedBefore || (chosen.Own.Any() && written.All(setting => IsStored(setting.Name)));
        _writtenOwn = _isKnown ? [.. Enumerable.Reverse(written).TakeWhile(setting => IsOwn(setting.Name)).Reverse()] : [.. written.Skip(PartOfPreset(written))];

        _wanted = Wanted();
        Settings = [.. _wanted.Select(Allowed).OfType<ConVarSetting>()];
        IsHeldBack = !Settings.SequenceEqual(_wanted);
        State = StateOf();
        IsPending = State == ConVarsBlockState.Pending && (HasLineToForget || !Settings.SequenceEqual(document.Block?.Settings ?? []));
    }

    public ConVarEntry? Replaced { get; }

    public bool CanReplaceByHand { get; }

    public ConVarSetting? TakeOver { get; }

    public IReadOnlyList<ConVarEntry> Outside { get; }

    public ConVarEntry? ByHand { get; }

    public IReadOnlyList<ConVarEntry> ConfigByHand { get; }

    public IReadOnlyList<ConVarSetting> Settings { get; }

    public bool IsHeldBack { get; }

    public bool StaysEdited => Settings.Count == 0 && _document.Block is { IsIntact: false, Settings: [_, ..] } block
        && block.Settings.All(setting => _wanted.Any(wanted => IsSameName(wanted.Name, setting.Name)));

    public string? UnknownFieldOfView => State == ConVarsBlockState.Edited && _document.Block is { IsIntact: true } ? WrittenFieldOfView : null;

    public string? WrittenFieldOfView => _writtenOwn is [.., var last] && IsFieldOfView(last.Name) ? last.Value : null;

    public bool IsConfigWritten => State == ConVarsBlockState.InPlace || IsChosen((_document.Block?.Settings ?? []).SkipLast(_writtenOwn.Count).ToList(), _wanted.SkipLast(_own.Count));

    public bool IsOwnWritten => State == ConVarsBlockState.InPlace || (!HasLineToForget && !HasSettingToForget && IsChosen(_writtenOwn, _own));

    public IReadOnlyList<ConVarChoice> UnknownSettings()
    {
        if (State != ConVarsBlockState.Edited || _document.Block is not { IsIntact: true })
        {
            return [];
        }

        var theirs = Adoptable()?.Settings
            ?? _writtenOwn.Where(setting => !IsFieldOfView(setting.Name)).Select(setting => new ConVarChoice(setting.Name, setting.Value, IsOn: true));
        return [.. theirs.Where(choice => choice.IsOn && !IsStored(choice.Name) && EngineSettings.Find(choice.Name)?.Accepts(choice.Value) == true)];
    }

    public ConVarsBlockState State { get; }

    public bool IsPending { get; }

    public static bool TryRead(
        ConfigFileContent content,
        [NotNullWhen(true)] out ConVarsDocument? document,
        [NotNullWhen(false)] out ConVarsRejection? rejection)
    {
        document = null;
        rejection = content switch
        {
            { IsLink: true } => ConVarsRejection.Link,
            { TooLarge: true } => ConVarsRejection.Unreadable,
            { Exists: false } => ConVarsRejection.Missing,
            _ => null,
        };
        return rejection is null && ConVarsDocument.TryParse(content.Bytes, out document, out rejection);
    }

    public static IReadOnlyList<ConVarEntry> Somebodys(IReadOnlyList<ConVarEntry> outside, IReadOnlyList<string> names, ConVarsOwnBlock? own)
    {
        var asked = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, ConVarEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in outside.Where(entry => asked.Contains(entry.Name)))
        {
            var isStock = PerformanceCatalog.Find(entry.Name) is { } fact
                ? fact.IsStock(entry.Value)
                : own is { IsIntact: true } && own.Settings.Any(setting => IsSameName(setting.Name, entry.Name));
            if (!isStock)
            {
                found[entry.Name] = entry;
            }
        }

        return [.. names.Select(found.GetValueOrDefault).OfType<ConVarEntry>()];
    }

    public ChosenConVars? Adoptable()
    {
        if (State != ConVarsBlockState.Edited || _document.Block is not { HasOtherEntries: false } block)
        {
            return null;
        }

        var inBlock = new Dictionary<string, ConVarSetting>(StringComparer.OrdinalIgnoreCase);
        foreach (var setting in block.Settings)
        {
            inBlock[setting.Name] = setting;
        }

        var config = _chosen.Performance.Config;
        var configs = (config?.Values ?? []).Where(value => value.IsOn).Select(value => value.Name)
            .Concat(block.Settings.Take(PartOfPreset(block.Settings, out var preset)).Select(setting => setting.Name).Where(name => preset!.Any(value => IsSameName(value.Name, name))))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = new Dictionary<string, ConVarSetting>(StringComparer.OrdinalIgnoreCase);
        foreach (var setting in EngineSettings.All.Where(setting => !configs.Contains(setting.Name) || _own.Any(mine => IsSameName(mine.Name, setting.Name))))
        {
            if (inBlock.Remove(setting.Name, out var theirs))
            {
                if (!setting.Accepts(theirs.Value))
                {
                    return null;
                }

                own[setting.Name] = theirs;
            }
        }

        var value = own.GetValueOrDefault(FieldOfView.Name) is { } fieldOfView && FieldOfView.TryRead(fieldOfView.Value, out var read, out _) ? read : null;
        var settings = _chosen.Settings.Select(OwnAdopted)
            .Concat(own.Values.Where(setting => !IsFieldOfView(setting.Name) && !IsStored(setting.Name)).Select(setting => new ConVarChoice(setting.Name, setting.Value, IsOn: true)));

        var values = config?.Values.Select(Adopted).ToList() ?? [];
        return inBlock.Count == 0
            ? new ChosenConVars(
                new ConVarChoice(FieldOfView.Name, value ?? _chosen.FieldOfView?.Value ?? FieldOfView.Suggested, IsOn: value is not null),
                [.. EngineSettings.InBlockOrder(settings)],
                _chosen.Performance with { Config = config is null ? null : config with { Values = values } })
            : null;

        ConVarChoice OwnAdopted(ConVarChoice stored) => own.TryGetValue(stored.Name, out var setting) ? stored with { Value = setting.Value, IsOn = true }
            : _settingsByHand.Any(entry => IsSameName(entry.Name, stored.Name)) ? stored
            : stored with { IsOn = false };

        ConVarChoice Adopted(ConVarChoice stored)
        {
            if (inBlock.TryGetValue(stored.Name, out var setting) && ConVarsPatcher.Accepts(setting))
            {
                inBlock.Remove(stored.Name);
                return stored with { Value = setting.Value, IsOn = true };
            }

            var isElsewhere = ConfigByHand.Any(entry => IsSameName(entry.Name, stored.Name)) || own.ContainsKey(stored.Name);
            return isElsewhere ? stored : stored with { IsOn = false };
        }
    }

    private bool HasLineToForget => _chosen.FieldOfView?.Replaces is not null;

    private static ConVarEntry? ReplaceableIn(ConVarsDocument document) =>
        document.OtherManagers.Count == 0
        && Somebodys(document.Outside, [FieldOfView.Name], document.Block) is [{ Owner: ConVarsOwner.File, Value: { } value } entry]
        && Somebodys(Without(document.Outside, new ConVarSetting(FieldOfView.Name, value)), [FieldOfView.Name], document.Block).Count == 0 ? entry : null;

    private static List<ConVarEntry> Without(IReadOnlyList<ConVarEntry> outside, ConVarSetting line) =>
        [.. outside.Where(entry => !ConVarsPatcher.IsLine(entry, line))];

    private static bool IsSameName(string name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    internal static bool IsFieldOfView(string name) => IsSameName(name, FieldOfView.Name);

    private bool HasSettingToForget
    {
        get
        {
            var written = _document.Block?.Settings ?? [];
            return written.Skip(PartOfPreset(written)).Any(setting => IsStored(setting.Name) && !IsOwn(setting.Name)
                && _chosen.Performance.Config?.Values.Any(value => value.IsOn && IsSameName(value.Name, setting.Name) && value.Value != setting.Value) == true);
        }
    }

    private bool IsStored(string name) => _chosen.Own.Any(choice => IsSameName(choice.Name, name));

    private bool IsOwn(string name) => _chosen.Own.FirstOrDefault(choice => IsSameName(choice.Name, name)) is { } choice
        && (choice.IsOn || _chosen.Performance.Config?.Values.Any(value => value.IsOn && IsSameName(value.Name, name)) != true);

    private static int PartOfPreset(IReadOnlyList<ConVarSetting> written) => PartOfPreset(written, out _);

    private static int PartOfPreset(IReadOnlyList<ConVarSetting> written, out IReadOnlyList<ConVarChoice>? preset)
    {
        var names = written.Select(setting => setting.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        preset = null;
        var most = 0;
        foreach (var values in names.Count == 0 ? [] : PerformanceCatalog.Configs.Select(config => ChosenConfig.Of(config).Values))
        {
            var found = values.Count(value => names.Contains(value.Name));
            if (found > most && values.Count(value => value.IsOn && names.Contains(value.Name)) * 2 > values.Count(value => value.IsOn))
            {
                (preset, most) = (values, found);
            }
        }

        var (last, end) = (-1, 0);
        var places = (preset ?? []).Index().ToDictionary(value => value.Item.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (at, setting) in written.Index())
        {
            if (places.TryGetValue(setting.Name, out var place) && place.Index > last && PerformanceCatalog.Find(setting.Name)?.IsSame(setting.Value, place.Item.Value) == true)
            {
                (last, end) = (place.Index, at + 1);
            }
        }

        return end;
    }

    private List<ConVarSetting> Wanted()
    {
        var own = _own.Select(setting => setting.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byHand = _document.OtherManagers.Count > 0 ? [] : ConfigByHand.Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. (_chosen.Performance.Config?.Values ?? []).Where(value => value.IsOn && !byHand.Contains(value.Name) && !own.Contains(value.Name))
                .Select(value => new ConVarSetting(value.Name, value.Value)),
            .. _own,
        ];
    }

    private ConVarSetting? Allowed(ConVarSetting wanted) =>
        _document.OtherManagers.Count == 0 && !_settingsByHand.Append(ByHand).Any(entry => entry is not null && IsSameName(entry.Name, wanted.Name)) ? wanted
        : _document.Block is { IsIntact: true } block ? block.Settings.FirstOrDefault(setting => IsSameName(setting.Name, wanted.Name))
        : null;

    private ConVarsBlockState StateOf()
    {
        if (_document.Block is not { } block)
        {
            return _wanted.Count == 0 && !HasLineToForget ? ConVarsBlockState.None : ConVarsBlockState.Pending;
        }

        return !block.IsIntact || !_isKnown ? ConVarsBlockState.Edited
            : block.Settings.Count > 0 && !HasLineToForget && IsChosen(block.Settings, _wanted) ? ConVarsBlockState.InPlace
            : ConVarsBlockState.Pending;
    }

    private bool IsChosen(IReadOnlyList<ConVarSetting> settings, IEnumerable<ConVarSetting> wanted)
    {
        var written = settings.Select(setting => setting.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byHand = ConfigByHand.Concat(_settingsByHand).Append(ByHand).OfType<ConVarEntry>().Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return settings.SequenceEqual(wanted.Where(setting => written.Contains(setting.Name) || !byHand.Contains(setting.Name)));
    }
}
