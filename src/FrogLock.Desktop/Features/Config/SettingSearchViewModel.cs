using System.Collections.Frozen;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public abstract partial class SettingResult : ObservableObject
{
    public abstract bool IsRow { get; }

    public abstract string Spoken { get; }
}

public sealed class SettingHeading(string name) : SettingResult
{
    public string Name { get; } = name;

    public override bool IsRow => false;

    public override string Spoken => Name;
}

public sealed partial class SettingResultRow : SettingResult
{
    private static readonly FrozenDictionary<string, int> _presets = PerformanceCatalog.Configs
        .SelectMany(config => config.Values.Select(value => value.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        .CountBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly string? _spokenState;

    public SettingResultRow(FoundSetting setting, string text)
    {
        ArgumentNullException.ThrowIfNull(setting);
        Setting = setting;
        Found = ConfigSearch.Mark(setting.Code, text);
        Page = EngineSettings.Find(setting.Code) is { } own ? IconOf(own)
            : AutoexecCatalog.Find(setting.Code) is { } command ? ConfigViewModel.PageOf(command.Category)
            : ConfigPage.Custom;
        if (IsPreset)
        {
            var (count, all) = (_presets.GetValueOrDefault(setting.Code), PerformanceCatalog.Configs.Count);
            State = Localized.Format(Strings.Config_SetByPresets, count, all);
            _spokenState = Localized.Format(Strings.Config_SetByPresetsSpoken, count, all);
        }
    }

    public FoundSetting Setting { get; }

    public string? Title => Setting.Title;

    public bool HasTitle => Title is not null;

    public FoundText Found { get; }

    public ConfigPage Page { get; }

    public bool IsPreset => Setting.Home == SettingHome.Presets;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string State { get; set; } = "";

    public override bool IsRow => true;

    public override string Spoken => string.Join(". ", new[] { Title, Setting.Code, _spokenState ?? State }.OfType<string>());

    private static ConfigPage IconOf(EngineSetting setting) => setting is { Group: { } group } ? ConfigPage.EngineCamera + (int)group : setting.Fact.Category switch
    {
        ConVarCategory.Shadows => ConfigPage.EngineShadows,
        ConVarCategory.Lighting or ConVarCategory.Effects => ConfigPage.EngineLighting,
        ConVarCategory.Textures => ConfigPage.EngineTextures,
        ConVarCategory.World or ConVarCategory.Characters => ConfigPage.EngineWorld,
        ConVarCategory.Interface => ConfigPage.EngineMenus,
        ConVarCategory.Sound => ConfigPage.Sound,
        ConVarCategory.Network => ConfigPage.Network,
        ConVarCategory.Camera => ConfigPage.EngineCamera,
        _ => ConfigPage.Performance,
    };

    internal bool IsCode(string code) => string.Equals(code, Setting.Code, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class SettingSearchViewModel : ObservableObject
{
    private const int FoldedPresets = 8;

    private readonly IReadOnlyDictionary<string, CommandRow> _commands;
    private readonly PerformanceViewModel _performance;
    private List<SettingResultRow> _rows = [];

    private bool _changing;

    public SettingSearchViewModel(IReadOnlyDictionary<string, CommandRow> commands, PerformanceViewModel performance) =>
        (_commands, _performance) = (commands, performance);

    public event Action<FoundSetting>? Chosen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(ShowsResults))]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsResults), nameof(CountText))]
    public partial bool IsInPresets { get; set; }

    public bool IsSearching => !string.IsNullOrWhiteSpace(Text);

    public bool ShowsResults => IsSearching && !IsInPresets;

    public AvaloniaList<SettingResult> Results { get; } = [];

    [ObservableProperty]
    public partial SettingResult? Selected { get; set; }

    public bool HasResults => _rows.Count > 0;

    public SettingResultRow? First => _rows.FirstOrDefault();

    public string? CountText
    {
        get
        {
            if (!IsSearching)
            {
                return null;
            }

            var presets = _performance.Configs.Where(row => row.Matches is not null).ToList();
            return IsInPresets ? Localized.Format(Strings.Config_InPresets, presets.Count(row => row.Matches > 0), presets.Count)
                : _rows.Count == 1 ? Strings.Config_OneResult
                : Localized.Format(Strings.Config_Results, Formats.Count(_rows.Count));
        }
    }

    public string? NothingText => ShowsResults && !HasResults ? Localized.Format(Strings.Config_NothingMatches, Text.Trim()) : null;

    public bool CanBeCommand => NothingText is not null
        && (CustomCommand.TryParse(Text, out _) == CustomCommandProblem.None || CustomCommand.TryParse($"{Text.Trim()} 0", out _) == CustomCommandProblem.None);

    [ObservableProperty]
    public partial FoldedRows? Presets { get; private set; }

    [RelayCommand]
    public void Clear() => Text = "";

    internal void Refresh() => Find();

    internal FoundSetting? SettingOf(string code)
    {
        var known = ConfigSearch.All.FirstOrDefault(setting => string.Equals(setting.Code, code, StringComparison.OrdinalIgnoreCase));
        return known is null or { Home: SettingHome.Presets } && _commands.TryGetValue(code, out var own)
            ? new FoundSetting(own.Name, known?.Title, SettingHome.Commands) : known;
    }

    internal FoundSetting? Reveal(string code)
    {
        if (SettingOf(code) is not { } setting)
        {
            return null;
        }

        if (!_rows.Exists(row => row.IsCode(code)))
        {
            Text = setting.Code;
        }

        var found = _rows.Find(row => row.IsCode(code));
        if (found is { IsPreset: true } && Presets is { IsOpen: false } folded && !folded.Shown.Contains(found))
        {
            folded.ToggleCommand.Execute(null);
        }

        Mark(found);
        return setting;
    }

    internal void Show()
    {
        foreach (var row in _rows)
        {
            row.State = row.Setting.Home switch
            {
                SettingHome.Engine => _performance.RowOf(row.Setting.Code).State,
                SettingHome.Commands => _commands.GetValueOrDefault(row.Setting.Code) is { IsOn: true } command
                    ? Localized.Format(Strings.Config_On, command.ShownValue) : Strings.Config_Off,
                _ => row.State,
            };
        }
    }

    partial void OnTextChanged(string value)
    {
        _performance.Filter(value);
        Find();
    }

    partial void OnSelectedChanged(SettingResult? value)
    {
        if (!_changing && value is SettingResultRow row)
        {
            Chosen?.Invoke(row.Setting);
        }
    }

    private void Find()
    {
        var selected = (Selected as SettingResultRow)?.Setting.Code;
        _rows = [.. ConfigSearch.Find(Text, _commands.Values.Where(row => row.IsCustom).Select(row => row.Name)).Select(setting => new SettingResultRow(setting, Text))];
        Show();
        if (Presets is { } before)
        {
            before.PropertyChanged -= OnFolded;
        }

        var presets = _rows.Where(row => row.IsPreset).ToList();
        Presets = presets.Count == 0 ? null : new FoldedRows(Strings.Config_OnlyInPresets, presets, FoldedPresets);
        if (Presets is { } folded)
        {
            folded.PropertyChanged += OnFolded;
        }

        List<SettingResult> results = [];
        Add(Strings.Config_SectionCommands, _rows.Where(row => row.Setting.Home == SettingHome.Commands));
        Add(Strings.Config_SectionEngine, _rows.Where(row => row.Setting.Home == SettingHome.Engine));
        Add(Strings.Config_OnlyInPresets, Presets?.Shown.Cast<SettingResult>() ?? []);
        _changing = true;
        Results.Clear();
        Results.AddRange(results);
        _changing = false;
        Mark(selected is null ? null : results.OfType<SettingResultRow>().FirstOrDefault(row => row.IsCode(selected)));
        foreach (var name in new[] { nameof(HasResults), nameof(First), nameof(CountText), nameof(NothingText), nameof(CanBeCommand) })
        {
            OnPropertyChanged(name);
        }

        void Add(string heading, IEnumerable<SettingResult> rows)
        {
            if (rows.Any())
            {
                results.Add(new SettingHeading(heading));
                results.AddRange(rows);
            }
        }
    }

    private void OnFolded(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FoldedRows.Shown) || Presets is not { } presets)
        {
            return;
        }

        var last = Results.Count - 1;
        while (Results[last] is not SettingHeading)
        {
            last--;
        }

        var shown = Results.Count - last - 1;
        _changing = true;
        if (presets.Shown.Count > shown)
        {
            Results.AddRange(presets.Shown.Skip(shown).Cast<SettingResult>());
        }
        else
        {
            Results.RemoveRange(last + 1 + presets.Shown.Count, shown - presets.Shown.Count);
        }

        _changing = false;
    }

    internal void Unmark() => Mark(null);

    private void Mark(SettingResultRow? row)
    {
        _changing = true;
        Selected = row;
        _changing = false;
    }

    partial void OnIsInPresetsChanged(bool value)
    {
        OnPropertyChanged(nameof(NothingText));
        OnPropertyChanged(nameof(CanBeCommand));
    }
}
