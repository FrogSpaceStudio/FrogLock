using System.Collections.Frozen;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Installations;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class PerformanceViewModel : ObservableObject
{
    private const int FoldedAdvanced = 12;

    private static readonly List<ConVarCategory> _categories =
    [
        ConVarCategory.Shadows, ConVarCategory.Lighting, ConVarCategory.Effects, ConVarCategory.Textures, ConVarCategory.World, ConVarCategory.Characters,
        ConVarCategory.Processor, ConVarCategory.Network, ConVarCategory.Sound, ConVarCategory.Interface, ConVarCategory.Camera, ConVarCategory.Other,
    ];

    private readonly ConVarsState _conVars;
    private readonly AutoexecState _autoexec;
    private readonly InstallationState _installations;
    private readonly Action<Func<Task>, bool> _order;

    private readonly Action<Func<Task>, bool> _choose;

    private readonly FrozenDictionary<string, EngineRow> _rows;

    private Dictionary<string, string> _fromPreset = [];

    private HashSet<string> _commands = [];

    private string? _lastInUse;
    private string _search = "";
    private bool _choosing;

    public PerformanceViewModel(ConVarsState conVars, AutoexecState autoexec, InstallationState installations, Action<Func<Task>, bool> order,
        IReadOnlyList<PerformanceConfig>? configs = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        _conVars = conVars;
        _autoexec = autoexec;
        _installations = installations;
        _choose = order;
        _order = (asked, writes) =>
        {
            HasPicked = true;
            order(asked, writes);
        };
        Settings = [.. Sections.Select(section => new ConfigGroup(section.Page, section.Name))];
        Configs = [new((string?)null), .. (configs ?? PerformanceCatalog.Configs).Select(config => new CommunityConfigRow(config))];
        SelectedSetting = Settings[0];
        Advanced = [.. AdvancedSections.Select(section => new ConfigGroup(section.Page, section.Name) { Context = Formats.Count(section.Rows.Count) })];
        _rows = Sections.Concat(AdvancedSections).SelectMany(section => section.Rows).ToFrozenDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var row in _rows.Values)
        {
            row.Chosen += Choose;
        }

        Open = PageOf(Configs[0]);
        Turn(Configs[0]);
    }

    public IReadOnlyList<EngineSection> Sections { get; } = [.. EngineSettings.Menu.GroupBy(setting => setting.Group!.Value)
        .Select(group => new EngineSection(ConfigPage.EngineCamera + (int)group.Key, EngineTexts.Group(group.Key), [.. group.Select(setting => new EngineRow(setting))]))];

    public IReadOnlyList<EngineSection> AdvancedSections { get; } = [.. EngineSettings.Advanced.GroupBy(setting => setting.Fact.Category).OrderBy(group => _categories.IndexOf(group.Key))
        .Select(group => new EngineSection(ConfigPage.EngineAdvanced + (int)group.Key, ConVarTexts.Category(group.Key),
            [.. group.Select(setting => new EngineRow(setting)).OrderBy(row => !row.HasTitle)]))];

    public IReadOnlyList<ConfigGroup> Settings { get; }

    public IReadOnlyList<ConfigGroup> Advanced { get; }

    public string AdvancedCount { get; } = Formats.Count(EngineSettings.Advanced.Count);

    [ObservableProperty]
    public partial bool ShowsAdvanced { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PresetViewName), nameof(HasPreset))]
    public partial string ChangedText { get; private set; } = Strings.Config_AllDefault;

    public ObservableCollection<CommunityConfigRow> Configs { get; }

    [ObservableProperty]
    public partial ConfigGroup? SelectedSetting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMenu))]
    public partial ConfigGroup? SelectedAdvanced { get; set; }

    public bool IsMenu => SelectedAdvanced is null;

    [ObservableProperty]
    public partial FoldedRows? AdvancedRows { get; private set; }

    internal ConfigPage Place => (SelectedAdvanced ?? SelectedSetting)?.Page ?? ConfigPage.EngineCamera;

    [ObservableProperty]
    public partial CommunityConfigRow? SelectedConfig { get; set; }

    [ObservableProperty]
    public partial CommunityConfigViewModel Open { get; private set; }

    public bool HasPreset => InUse is not null;

    public string PresetViewName => $"{Configs.FirstOrDefault(row => row.Id is not null && row.Id == InUse)?.Name}. {Strings.Config_View}";

    public string FilePath { get; } = "game/citadel/gameinfo.gi";

    internal string? Folder => _installations.Selected is { } selected ? Path.Join(selected.Installation.Root, "game", "citadel") : null;

    internal Action? ClearSearch { get; set; }

    internal Func<Uri, Task<bool>>? OpenLink { get; set; }

    internal string? InUse => Reading?.Config?.Id;

    internal bool HasPicked { get; private set; }

    internal bool HasChosen => HasOwn || Reading is { Config: not null } or { Replaced: not null };

    internal bool CanAnswer => _conVars.CanAnswer || (AutoexecTexts.NeedsPermission(Config) && _conVars.CannotAnswer is null);

    internal string? KeptText => _conVars.KeptAt is { } kept ? Localized.Format(Strings.Config_KeptAt, "gameinfo.gi", kept) : null;

    private IEnumerable<EngineRow> Rows => _rows.Values;

    private bool HasOwn => Reading is { HasOwn: true };

    private ConVarsReading? Reading => _conVars.Reading;

    private string? OtherManager => Reading is { OtherManagers: { Count: > 0 } managers } ? NameOf(managers.Min()) : null;

    private Capability Config => _installations.Capabilities.Config;

    internal (string Text, string Mine, string? Theirs)? QuestionOf(CommunityConfigViewModel? preset) => Reading switch
    {
        not { Block: ConVarsBlockState.Edited } => null,
        { OtherManagers.Count: > 0 } when HasChosen => null,
        { StaysEdited: true } => null,
        { ByHand: not null, Config: null, UnknownSettings.Count: 0 } reading
            when !reading.Settings.Concat(reading.AdoptableSettings).Any(setting => setting.IsOn) && (preset is null || HasOwn) => null,
        _ when _conVars.IsUnread || _conVars.IsAnswering || !CanWrite => null,
        { OtherManagers.Count: > 0, FieldOfView: null, Settings.Count: 0, HasAppliedBefore: false } => (Strings.Config_BlockUnknown, Strings.Config_RemoveIt, null),
        { OtherManagers.Count: > 0 } => (Strings.Config_FieldOfViewEdited, Strings.Config_RemoveIt, null),
        { FieldOfView: null, Settings.Count: 0, Config: null, HasAppliedBefore: false, Adoptable: { IsOn: true } theirs, AdoptableSettings.Count: 0 } =>
            (Localized.Format(Strings.Config_FieldOfViewUnknown, theirs.Value), Strings.Config_RemoveIt, Strings.Config_KeepIt),
        { FieldOfView: null, Settings.Count: 0, Config: null, HasAppliedBefore: false } reading => (Strings.Config_BlockUnknown, Strings.Config_RemoveIt, KeepsSome(reading) ? Strings.Config_KeepIt : null),
        { HasOwn: false, Config: null } reading => (Strings.Config_FieldOfViewEdited, Strings.Config_RemoveIt, KeepsSome(reading) ? Strings.Config_KeepTheFiles : null),
        { Adoptable: null } => (Strings.Config_FieldOfViewEdited, Strings.Config_UseFrogLocks, null),
        _ => (Strings.Config_FieldOfViewEdited, Strings.Config_UseFrogLocks, Strings.Config_KeepTheFiles),
    };

    private static bool KeepsSome(ConVarsReading reading) => reading is { Adoptable.IsOn: true } || reading.AdoptableSettings.Any(setting => setting.IsOn);

    internal string? QuestionHintOf(CommunityConfigViewModel? preset) => QuestionOf(preset) is null ? null
        : _conVars is { Saving: ConVarsSaving.Failed, Problem: { } problem } ? Localized.Format(Strings.Config_NotSaved, problem)
        : _conVars.CannotAnswer;

    internal (ConfigTone Tone, string? Text, bool CanRetry) StateOf(CommunityConfigViewModel? preset) => FileState is { } blocked ? blocked : _installations switch
    {
        _ when OtherManager is { } manager => (ConfigTone.Info, Localized.Format(Strings.Config_OtherManagersConfig, manager), false),
        _ when QuestionOf(preset) is not null || !IsAffected(preset) => (ConfigTone.Info, null, false),
        _ when IsWritten(preset) => (preset is null ? !HasOwn : preset is not { Id: not null, IsInUse: true }) ? (ConfigTone.Info, null, false) : (ConfigTone.Saved,
            _installations.Capabilities.Game is GameRunState.Running or GameRunState.Starting ? Strings.Config_SavedBeforeTheGameStarted : Strings.Config_Saved, false),
        _ => _conVars.Saving switch
        {
            ConVarsSaving.TakenAway => (ConfigTone.Failed, Reading?.Config is null ? Strings.Config_TakenAway : HasOwn ? Strings.Config_BothTakenAway : Strings.Config_ConfigTakenAway, true),
            ConVarsSaving.Failed => (ConfigTone.Failed, Localized.Format(Strings.Config_NotSaved, _conVars.Problem), true),
            ConVarsSaving.WaitingForGame => (ConfigTone.Saving,
                _installations.Capabilities.Game == GameRunState.SteamUpdating ? Strings.Config_SavesWhenSteamEnds : Strings.Config_SavesWhenDeadlockCloses, false),
            ConVarsSaving.Waiting or ConVarsSaving.Saving => (ConfigTone.Saving, Strings.Config_Saving, false),
            _ => (ConfigTone.Info, null, false),
        },
    };

    internal (ConfigTone Tone, string? Text, bool CanRetry)? FileState => _installations switch
    {
        { IsLoaded: true, Selected: null } => (ConfigTone.Failed, CapabilityTexts.Reason(Config), false),
        { Selected: null } => (ConfigTone.Info, null, false),
        _ when _conVars.IsUnread => (ConfigTone.Failed, _conVars.Problem, false),
        _ when !CanWrite => (ConfigTone.Failed, CapabilityTexts.Reason(Config), false),
        _ when Reading is null => (ConfigTone.Info, Strings.Config_ReadingFile, false),
        _ => null,
    };

    private bool CanWrite => Config.IsAvailable || AutoexecTexts.NeedsPermission(Config);

    internal Task ResolveAsync(ConVarsResolution resolution) => _conVars.ResolveAsync(resolution);

    internal Task RetryAsync() => _conVars.RetryAsync();

    internal void OpenConfig(string? id)
    {
        if (Configs.FirstOrDefault(row => row.Id == id) is { } row)
        {
            HasPicked = true;
            Turn(row);
        }
        else
        {
            OpenFirst();
        }
    }

    internal void OpenFirst()
    {
        HasPicked = false;
        Turn(Configs.FirstOrDefault(row => row.Id == InUse) ?? Configs[0]);
    }

    internal void Filter(string text)
    {
        _search = text;
        foreach (var row in Configs)
        {
            row.Filter(text);
        }

        Open.Filter(text);
    }

    internal void StopAsking() => Open.StopAsking();

    internal void Show(bool isOrdering)
    {
        _fromPreset = Reading is { OtherManagers.Count: 0, Config: { } config }
            ? config.Values.Where(value => value.IsOn).ToDictionary(value => value.Name, value => value.Value, StringComparer.OrdinalIgnoreCase) : [];
        _commands = (_autoexec.Reading?.Choices ?? []).Where(choice => choice.IsOn).Select(choice => choice.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            ShowRow(row, isOrdering);
        }

        foreach (var (group, section) in Settings.Zip(Sections).Concat(Advanced.Zip(AdvancedSections)))
        {
            var (changed, count) = (section.Rows.Count(row => row.IsChanged), Formats.Count(section.Rows.Count));
            group.Context = changed > 0 ? Localized.Format(Strings.Config_SetByPresets, Formats.Count(changed), count)
                : section.Page >= ConfigPage.EngineAdvanced ? count
                : section.Rows.Any(row => row.IsFromPreset) ? Strings.Config_FromPreset
                : Strings.Config_Default;
        }

        ShowConfigs(isOrdering);
        var all = Rows.Count(row => row.IsChanged);
        ChangedText = InUse is { } id
            ? string.Join(" · ", new[] { Localized.Format(Strings.Config_PresetInUse, Configs.First(row => row.Id == id).Name), all == 0 ? null : ConVarTexts.ChangedByYou(all) }.OfType<string>())
            : all > 0 ? Localized.Format(Strings.Config_ChangedOf, Formats.Count(all), Formats.Count(EngineSettings.All.Count))
            : Strings.Config_AllDefault;
    }

    private void Choose(EngineRow row)
    {
        var isOn = row.IsOn && (row.IsFieldOfView || FromPreset(row.Name) is not null || !row.Setting.Fact.IsStock(row.Value));
        var value = isOn ? row.Value : null;
        _choose(row.IsFieldOfView ? () => _conVars.EditAsync(new FieldOfViewOrder(isOn, value)) : () => _conVars.EditAsync(new SettingOrder(row.Name, value)), true);
    }

    private EngineRow ChoiceIn(string name, string author)
    {
        var row = new EngineRow(EngineSettings.Find(name)!, author);
        ShowRow(row, isOrdering: false);
        row.Chosen += chosen =>
        {
            HasPicked = true;
            Choose(chosen);
        };
        return row;
    }

    private bool CanChoose => _installations.Selected is not null && Reading is not null && !_conVars.IsUnread && !_conVars.IsAnswering && CanWrite;

    private string? OwnIn(string name) => Reading?.OwnOf(name) is { IsOn: true } own
        && (string.Equals(name, FieldOfView.Name, StringComparison.OrdinalIgnoreCase) || FromPreset(name) is not null || PerformanceCatalog.Find(name)?.IsStock(own.Value) != true) ? own.Value : null;

    private void ShowRow(EngineRow row, bool isOrdering)
    {
        var canWrite = CanChoose;
        var line = row.IsFieldOfView ? Reading?.ByHand : Reading?.LineOf(row.Name);
        var own = Reading?.OwnOf(row.Name);
        var canReplace = row.IsFieldOfView && Reading is { CanReplaceByHand: true };
        if (!isOrdering)
        {
            var value = line is not null ? line.Value
                : own?.Value ?? (row.IsFieldOfView ? Reading?.Adoptable?.Value ?? _conVars.LastByHand ?? FieldOfView.Suggested : null);
            row.ShowPreset(FromPreset(row.Name));
            var isOwn = OwnIn(row.Name) is not null;
            row.ShowChoice(line is not null || isOwn, value);
            row.State = line switch
            {
                { Owner: ConVarsOwner.File } => Localized.Format(Strings.Config_ByHandValue, row.ShownValue),
                not null => $"{NameOf(line.Owner)} · {row.ShownValue}",
                _ => isOwn ? row.ShownValue : row.StockText,
            };
        }

        row.Source = line switch
        {
            null => _commands.Contains(row.Name) && EngineSettings.Find(row.Name) is { Group: null } ? Strings.Config_AlsoInAutoexec : null,
            _ when canReplace => Localized.Format(Strings.Config_ByHandUntilChanged, Raw(line)),
            { Owner: ConVarsOwner.File } => Localized.Format(Strings.Config_SetByHand, Raw(line)),
            _ => Localized.Format(Strings.Config_SetByManager, NameOf(line.Owner), Raw(line)),
        };
        var canChoose = canWrite && OtherManager is null && (line is null || canReplace);
        row.Enable(canChoose, canWrite && (canChoose || own is not null));
    }

    private string? FromPreset(string name) => _fromPreset.TryGetValue(name, out var value)
        && (Reading!.LineOf(name) is null || (Reading.CanReplaceByHand && string.Equals(name, FieldOfView.Name, StringComparison.OrdinalIgnoreCase))) ? value : null;

    internal EngineRow RowOf(string code) => _rows[code];

    internal void Select(ConfigPage page)
    {
        ShowsAdvanced |= page >= ConfigPage.EngineAdvanced;
        if (page >= ConfigPage.EngineAdvanced)
        {
            SelectedAdvanced = Advanced.First(group => group.Page == page);
        }
        else
        {
            SelectedSetting = Settings.First(group => group.Page == page);
        }
    }

    partial void OnSelectedSettingChanged(ConfigGroup? value) => SelectedAdvanced = value is null ? SelectedAdvanced : null;

    partial void OnSelectedAdvancedChanged(ConfigGroup? value)
    {
        SelectedSetting = value is null ? SelectedSetting : null;
        AdvancedRows = value is null ? null : new FoldedRows(value.Name, AdvancedSections.First(section => section.Page == value.Page).Rows, FoldedAdvanced);
    }

    partial void OnShowsAdvancedChanged(bool value)
    {
        if (!value && SelectedAdvanced is not null)
        {
            SelectedSetting = Settings[0];
        }
    }

    internal void ShowSetters(SettingViewModel page) => page.Show(SettingSetter.Of(page.Setting.Code, Configs, Reading), Configs.Count(row => row.Id is not null));

    private bool IsAffected(CommunityConfigViewModel? preset) => preset is null || (Reading?.Config is { } inUse ? preset.Id == inUse.Id
        : _lastInUse is not null && (preset.Id is null || preset.Id == _lastInUse));

    private bool IsWritten(CommunityConfigViewModel? preset) =>
        Reading is { Block: not ConVarsBlockState.Edited } reading && (preset is null ? reading.IsOwnWritten : reading.IsConfigWritten);

    private void ShowConfigs(bool isOrdering)
    {
        var inUse = InUse;
        _lastInUse = Reading is null ? null : inUse ?? _lastInUse;
        ShowGone(inUse);
        if (!HasPicked && Reading is not null)
        {
            OpenFirst();
        }

        if (Open.Choice is { } choice)
        {
            ShowRow(choice, isOrdering);
        }

        foreach (var row in Configs)
        {
            row.IsInUse = Reading is not null && row.Id == inUse;
        }

        Open.Show(Reading, new ConfigSurroundings(
            CanChange: _installations.Selected is not null && Reading is not null && !_conVars.IsUnread && CanWrite && QuestionOf(Open) is null && !_conVars.IsAnswering,
            IsReadOnly: OtherManager is not null,
            Engine: Rows.Select(row => (row, Own: OwnIn(row.Name))).Where(row => row.Own is not null)
                .ToDictionary(row => row.row.Name, row => EngineTexts.ValueInPresets(row.row.Setting, row.Own!), StringComparer.OrdinalIgnoreCase),
            FromPreset: _fromPreset,
            Autoexec: _commands,
            isOrdering));
    }

    private void ShowGone(string? inUse)
    {
        if (Configs.FirstOrDefault(row => row is { Config: null, Id: not null } && row.Id != inUse) is { } gone)
        {
            if (SelectedConfig == gone)
            {
                Turn(Configs[0]);
            }

            Configs.Remove(gone);
        }

        if (inUse is not null && Configs.All(row => row.Id != inUse))
        {
            Configs.Add(new CommunityConfigRow(inUse));
        }
    }

    partial void OnSelectedConfigChanged(CommunityConfigRow? value)
    {
        if (!_choosing && value is not null)
        {
            HasPicked = true;
            Turn(value);
        }
    }

    private void Turn(CommunityConfigRow row)
    {
        _choosing = true;
        SelectedConfig = row;
        _choosing = false;
        if (Open.Id != row.Id)
        {
            Open = PageOf(row);
        }
    }

    private CommunityConfigViewModel PageOf(CommunityConfigRow row)
    {
        var page = new CommunityConfigViewModel(row, _conVars, _order, ChoiceIn, link => OpenLink is { } go ? go(link) : Task.FromResult(false), () => ClearSearch?.Invoke());
        page.Filter(_search);
        return page;
    }

    private static string Raw(ConVarEntry entry) => entry.Value ?? "{ }";

    internal static string NameOf(ConVarsOwner manager) => manager == ConVarsOwner.Grimoire ? "Grimoire" : "Deadlock Mod Manager";
}
