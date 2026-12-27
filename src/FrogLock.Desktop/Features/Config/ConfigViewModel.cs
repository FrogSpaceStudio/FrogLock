using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class ConfigViewModel : ScreenViewModel
{
    private static readonly ConfigPage[] _categories =
        [ConfigPage.Performance, ConfigPage.Interface, ConfigPage.Network, ConfigPage.Sound, ConfigPage.Mouse, ConfigPage.Camera];

    private readonly AutoexecState _autoexec;
    private readonly AutoexecFile _file;
    private readonly ConVarsState _conVars;
    private readonly InstallationState _installations;
    private readonly INavigator _navigator;
    private readonly Dictionary<string, CommandRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConfigGroup _custom = new(ConfigPage.Custom, Strings.Config_GroupCustom);

    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<string> _customNames = [];

    private ConfigPage _lastGroup = ConfigPage.Performance;

    private ConfigOrigin? _cameFrom;

    private IReadOnlyList<AutoexecTextLine>? _shown;

    private Func<Task>? _asked;

    private int _ordering;
    private bool _choosing;

    private bool _declined;

    public ConfigViewModel(AutoexecState autoexec, ConVarsState conVars, InstallationState installations, INavigator navigator)
    {
        _autoexec = autoexec;
        _file = new AutoexecFile(autoexec, installations);
        _conVars = conVars;
        _installations = installations;
        _navigator = navigator;
        Performance = new PerformanceViewModel(conVars, autoexec, installations, (order, writes) => Loading = OrderAsync(order, writes));
        Performance.PropertyChanged += OnPerformanceChanged;
        Search = new SettingSearchViewModel(_rows, Performance);
        Search.PropertyChanged += OnSearchChanged;
        Search.Chosen += Choose;
        Performance.ClearSearch = Search.Clear;
        SelectedTab = Tabs[0];
        foreach (var command in AutoexecCatalog.All)
        {
            Add(new CommandRow(command, command.Name));
        }

        Groups =
        [
            new(ConfigPage.On, Strings.Config_GroupOn),
            new(ConfigPage.Performance, Strings.Config_GroupPerformance),
            new(ConfigPage.Interface, Strings.Config_GroupInterface),
            new(ConfigPage.Network, Strings.Config_GroupNetwork),
            new(ConfigPage.Sound, Strings.Config_GroupSound),
            new(ConfigPage.Mouse, Strings.Config_GroupMouse),
            new(ConfigPage.Camera, Strings.Config_GroupCamera),
        ];
        Turn(ConfigPage.Performance);
        Show();
    }

    public IReadOnlyList<ConfigTab> Tabs { get; } =
    [
        new(ConfigSection.Commands, Strings.Config_SectionCommands), new(ConfigSection.Engine, Strings.Config_SectionEngine),
        new(ConfigSection.Presets, Strings.Config_SectionPresets),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCommands), nameof(IsEngine), nameof(IsPresets), nameof(IsGameInfo), nameof(CommunityConfig), nameof(Setting), nameof(IsCommandsPage), nameof(IsEnginePage), nameof(PageTitle), nameof(FilePath))]
    public partial ConfigTab SelectedTab { get; set; }

    public bool IsCommands => SelectedTab.Section == ConfigSection.Commands;

    public bool IsEngine => SelectedTab.Section == ConfigSection.Engine;

    public bool IsPresets => SelectedTab.Section == ConfigSection.Presets;

    public bool IsGameInfo => Setting is { } setting ? setting.Setting.Home != SettingHome.Commands : !IsCommands;

    public PerformanceViewModel Performance { get; }

    public SettingSearchViewModel Search { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Setting), nameof(IsCommandsPage), nameof(IsEnginePage), nameof(IsGameInfo), nameof(PageTitle), nameof(FilePath))]
    public partial SettingViewModel? Found { get; private set; }

    public SettingViewModel? Setting => IsPresets ? null : Found;

    public bool IsEnginePage => IsEngine && Found is null;

    public bool IsCommandsPage => IsCommands && Found is null;

    public CommunityConfigViewModel? CommunityConfig => IsPresets ? Performance.Open : null;

    public ObservableCollection<ConfigGroup> Groups { get; }

    public ObservableCollection<CommandRow> Rows { get; } = [];

    [ObservableProperty]
    public partial ConfigGroup? SelectedGroup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle), nameof(IsGroupPage), nameof(IsOutsidePage), nameof(IsTextPage))]
    public partial ConfigPage Page { get; private set; }

    public string PageTitle => Setting is { } setting ? setting.ShownTitle : CommunityConfig is { } preset ? preset.Name : IsEnginePage ? Performance.SelectedAdvanced?.Name ?? Strings.Config_SectionEngine : Page switch
    {
        ConfigPage.Outside => Strings.Config_OutsideTitle,
        ConfigPage.Text => "autoexec.cfg",
        ConfigPage.Custom => _custom.Name,
        _ => Groups.First(group => group.Page == Page).Name,
    };

    public bool IsGroupPage => Page is not (ConfigPage.Outside or ConfigPage.Text);

    public bool IsOutsidePage => Page == ConfigPage.Outside;

    public bool IsTextPage => Page == ConfigPage.Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsList), nameof(ShowsPage))]
    public partial bool IsOneColumn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsList), nameof(ShowsPage))]
    public partial bool IsPageOpen { get; private set; }

    public bool ShowsList => !IsOneColumn || !IsPageOpen;

    public bool ShowsPage => !IsOneColumn || IsPageOpen;

    [ObservableProperty]
    public partial string? StateText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaved), nameof(IsSaving), nameof(IsFailed), nameof(IsInfo))]
    public partial ConfigTone StateTone { get; private set; }

    public bool IsSaved => StateTone == ConfigTone.Saved;

    public bool IsSaving => StateTone == ConfigTone.Saving;

    public bool IsFailed => StateTone == ConfigTone.Failed;

    public bool IsInfo => StateTone == ConfigTone.Info;

    [ObservableProperty]
    public partial bool CanRetry { get; private set; }

    [ObservableProperty]
    public partial string? KeptText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TurnAllOffCommand), nameof(AddCustomCommand))]
    public partial bool CanEdit { get; private set; }

    [ObservableProperty]
    public partial bool AsksPermission { get; private set; }

    [ObservableProperty]
    public partial string? PermissionFailure { get; private set; }

    [ObservableProperty]
    public partial bool ShowsPermission { get; private set; }

    [ObservableProperty]
    public partial string? DecisionText { get; private set; }

    [ObservableProperty]
    public partial string? MineText { get; private set; }

    [ObservableProperty]
    public partial string? TheirsText { get; private set; }

    [ObservableProperty]
    public partial bool CanAnswer { get; private set; }

    [ObservableProperty]
    public partial string? DecisionHint { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool ShowsTurnAllOff { get; private set; }

    [ObservableProperty]
    public partial string? TurnAllOffHint { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomCommand))]
    public partial string CustomText { get; set; } = "";

    [ObservableProperty]
    public partial string? CustomProblem { get; private set; }

    [ObservableProperty]
    public partial string OutsideText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasOutside { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<OutsideSection> Outside { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AutoexecTextLine> TextLines { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsFileMissing { get; private set; }

    [ObservableProperty]
    public partial bool HasFile { get; private set; }

    [ObservableProperty]
    public partial bool HasFolder { get; private set; }

    [ObservableProperty]
    public partial string? CopiedText { get; private set; }

    public string Footer { get; } = Localized.Format(Strings.Config_Footer, AutoexecCatalog.CheckedWith);

    public string FilePath => IsGameInfo ? Performance.FilePath : AutoexecFile.Shown;

    internal Func<string, Task>? OpenFolder { get; set; }

    internal Func<string, Task>? OpenFile { get; set; }

    internal Func<string, Task>? CopyText { get; set; }

    internal Action<ConfigPage>? ShowGroup { get; set; }

    internal Action? FocusCustom { get; set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal override object? Whereabouts => !IsOneColumn || !IsPageOpen ? null
        : CommunityConfig is { } preset ? new CommunityConfigPlace(preset.Id, _cameFrom)
        : Found is { } found ? new SettingPlace(found.Setting.Code, SelectedTab.Section)
        : IsEngine ? Performance.Place
        : Page;

    internal override void ReturnToPlace(object? place)
    {
        if (place is not null && Equals(place, _cameFrom?.Page))
        {
            RestoreTyped();
        }

        if (place is not null && (place is not SettingPlace setting || Search.SettingOf(setting.Code) is not null))
        {
            Enter(place is ConfigPage.Custom && !Groups.Contains(_custom) ? ConfigPage.Performance : place);
        }
        else if (IsOneColumn)
        {
            CloseToList();
        }
    }

    internal override void ReturnToStart()
    {
        CustomText = "";
        CustomProblem = null;
        Search.Clear();
        SelectedTab = Tabs[0];
        Turn(ConfigPage.Performance);
        Performance.OpenFirst();
        Performance.ShowsAdvanced = false;
        Performance.SelectedSetting = Performance.Settings[0];
        IsPageOpen = false;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _autoexec.PropertyChanged += OnChanged;
        _conVars.PropertyChanged += OnChanged;
        _installations.PropertyChanged += OnChanged;
        _held.Clear();
        Show();
        Loading = Task.WhenAll(_autoexec.RefreshAsync(), _conVars.RefreshAsync());
    }

    protected override void OnDeactivated()
    {
        _autoexec.PropertyChanged -= OnChanged;
        _conVars.PropertyChanged -= OnChanged;
        _installations.PropertyChanged -= OnChanged;
        StopAsking();
    }

    internal void OpenPage(ConfigPage page) => OpenPlace(page);

    internal void OpenPage(CommunityConfigRow config) => OpenPlace(new CommunityConfigPlace(config.Id));

    internal void OpenPage(SettingResultRow result) => OpenPlace(new SettingPlace(result.Setting.Code, SelectedTab.Section));

    private void OpenPlace(object place)
    {
        if (IsOneColumn && (!IsPageOpen || place is CommunityConfigPlace { From.Page: not null }))
        {
            _navigator.NavigateTo(new ConfigRoute(), place);
        }
        else
        {
            Enter(place);
        }
    }

    [RelayCommand]
    private void ClosePage()
    {
        if (!_navigator.GoBackTo(new ConfigRoute(), _cameFrom?.Page))
        {
            CloseToList();
        }
    }

    private void CloseToList()
    {
        RestoreTyped();
        SelectedTab = _cameFrom is { } from ? Tabs[(int)from.Tab] : SelectedTab;
        Turn(_lastGroup);
        IsPageOpen = false;
    }

    private void RestoreTyped() => Search.Text = _cameFrom?.Typed ?? Search.Text;

    private void Enter(object place)
    {
        SelectedTab = Tabs[(int)(place switch
        {
            CommunityConfigPlace => ConfigSection.Presets,
            SettingPlace opened => opened.Tab,
            >= ConfigPage.EngineCamera => ConfigSection.Engine,
            _ => ConfigSection.Commands,
        })];
        if (place is CommunityConfigPlace preset)
        {
            Performance.OpenConfig(preset.Id);
            _cameFrom = preset.From;
            if (preset.From?.Page is SettingPlace from)
            {
                Search.Text = from.Code;
            }
        }
        else if (place is SettingPlace setting)
        {
            Choose(Search.Reveal(setting.Code)!);
        }
        else
        {
            Found = null;
            if (place is ConfigPage page and < ConfigPage.EngineCamera)
            {
                Turn(page);
            }
        }

        IsPageOpen = true;
        if (place is ConfigPage group and >= ConfigPage.EngineCamera)
        {
            Performance.Select(group);
            ShowGroup?.Invoke(group);
        }
    }

    [RelayCommand]
    private void ViewPreset()
    {
        if (Performance.InUse is { } id)
        {
            OpenPlace(new CommunityConfigPlace(id, new ConfigOrigin(ConfigSection.Engine)));
        }
    }

    private void ViewSetter(string code, string preset)
    {
        var from = new ConfigOrigin(SelectedTab.Section, Whereabouts, Search.Text);
        Search.Text = code;
        OpenPlace(new CommunityConfigPlace(preset, from));
    }

    [RelayCommand]
    private void AddAsCustom()
    {
        var text = Search.Text.Trim();
        SelectedTab = Tabs[0];
        Search.Clear();
        CustomText = text;
        OpenPlace(_lastGroup);
        FocusCustom?.Invoke();
    }

    [RelayCommand]
    private void ViewOutside() => OpenPage(ConfigPage.Outside);

    [RelayCommand]
    private void ViewText() => OpenPage(ConfigPage.Text);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AllowAsync()
    {
        var asked = _asked;
        PermissionFailure = null;
        try
        {
            await _installations.DecideConfigWritesAsync(granted: true, CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            PermissionFailure = Localized.Format(Strings.Config_NotSaved, FailureTexts.Of(exception));
            return;
        }

        StopAsking();
        if (asked is not null)
        {
            await asked();
        }
    }

    [RelayCommand]
    private void NotNow()
    {
        _declined = true;
        StopAsking();
        Show();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task KeepMineAsync() => OrderAsync(IsGameInfo
        ? () => Performance.ResolveAsync(ConVarsResolution.UseMine) : () => _autoexec.ResolveAsync(AutoexecResolution.UseMine), writes: true);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task KeepTheirsAsync() => OrderAsync(IsGameInfo
        ? () => Performance.ResolveAsync(ConVarsResolution.AdoptTheirs) : () => _autoexec.ResolveAsync(AutoexecResolution.AdoptTheirs), writes: true);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RetryAsync() => OrderAsync(IsGameInfo ? Performance.RetryAsync : _autoexec.RetryAsync, writes: true);

    [RelayCommand(CanExecute = nameof(CanEdit), AllowConcurrentExecutions = false)]
    private Task TurnAllOffAsync() => OrderAsync(async () =>
    {
        _held.Clear();
        await _autoexec.EditAsync(new TurnAllOff());
    }, writes: true);

    [RelayCommand(CanExecute = nameof(CanAddCustom), AllowConcurrentExecutions = false)]
    private Task AddCustomAsync()
    {
        CustomProblem = CustomCommand.TryParse(CustomText, out var choice) switch
        {
            CustomCommandProblem.NotOneCommand => Strings.Config_CustomNotOne,
            CustomCommandProblem.Unsupported => Strings.Config_CustomUnsupported,
            _ => null,
        };
        if (choice is null)
        {
            return Task.CompletedTask;
        }

        var command = AutoexecCatalog.Find(choice.Name);
        if (command is not null && AutoexecValues.Normalize(command, choice.Value) is null)
        {
            CustomProblem = AutoexecTexts.Range(command);
            return Task.CompletedTask;
        }

        return OrderAsync(async () =>
        {
            await _autoexec.EditAsync(new TurnOn(choice.Name, choice.Value));
            CustomText = "";
            Turn(command is null ? ConfigPage.Custom : PageOf(command.Category));
        }, writes: true);
    }

    private bool CanAddCustom() => CanEdit && !string.IsNullOrWhiteSpace(CustomText);

    [RelayCommand]
    private Task RemoveAsync(CommandRow row) => OrderAsync(() => _autoexec.EditAsync(new Forget(row.Name)), writes: row.IsOn);

    [RelayCommand]
    private Task OpenConfigFolderAsync() => FolderOf() is { } folder && OpenFolder is { } open ? open(folder) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenInEditorAsync() => FolderOf() is { } folder && OpenFile is { } open ? open(Path.Join(folder, "autoexec.cfg")) : Task.CompletedTask;

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (CopyText is { } copy)
        {
            await copy(string.Join(Environment.NewLine, TextLines.Select(line => line.Text)));
            CopiedText = Strings.Config_Copied;
        }
    }

    partial void OnSelectedGroupChanged(ConfigGroup? value)
    {
        if (!_choosing && value is not null)
        {
            Turn(value.Page);
            IsPageOpen |= !IsOneColumn;
        }
    }

    private void OnPerformanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PerformanceViewModel.Open) && IsPresets)
        {
            StopAsking();
            _cameFrom = null;
            IsPageOpen |= !IsOneColumn && Performance.HasPicked;
            Show();
            OnPropertyChanged(nameof(CommunityConfig));
            OnPropertyChanged(nameof(PageTitle));
        }
        else if (e.PropertyName is nameof(PerformanceViewModel.SelectedSetting) or nameof(PerformanceViewModel.SelectedAdvanced) && IsEnginePage)
        {
            OnPropertyChanged(nameof(PageTitle));
            if (!IsOneColumn)
            {
                IsPageOpen = true;
                ShowGroup?.Invoke(Performance.Place);
            }
        }
    }

    private void Choose(FoundSetting setting)
    {
        if (Found?.Setting != setting)
        {
            Found = new SettingViewModel(setting, _rows.GetValueOrDefault(setting.Code), setting.Home == SettingHome.Engine ? Performance.RowOf(setting.Code) : null, ViewSetter);
        }

        IsPageOpen |= !IsOneColumn;
    }

    partial void OnFoundChanged(SettingViewModel? value)
    {
        if (value is null)
        {
            Search.Unmark();
        }

        StopAsking();
        Show();
    }

    private void OnSearchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingSearchViewModel.Text) && !Search.IsSearching && !IsPresets)
        {
            Found = null;
        }
    }

    partial void OnCustomTextChanged(string value) => CustomProblem = null;

    partial void OnSelectedTabChanged(ConfigTab oldValue, ConfigTab newValue)
    {
        if (oldValue is not null)
        {
            StopAsking();
            CopiedText = null;
            _cameFrom = null;
            Search.IsInPresets = IsPresets;
            Found = Search.IsSearching ? Found : null;
            IsPageOpen &= !IsOneColumn;
            Show();
        }
    }

    partial void OnAsksPermissionChanged(bool value) => ShowPermission();

    private void Turn(ConfigPage page)
    {
        if (page != Page)
        {
            StopAsking();
            _held.Clear();
            CopiedText = null;
        }

        Page = page;
        _lastGroup = IsGroupPage ? page : _lastGroup;
        _choosing = true;
        SelectedGroup = Groups.FirstOrDefault(group => group.Page == page);
        _choosing = false;
        ShowRows();
    }

    private async Task OrderAsync(Func<Task> order, bool writes)
    {
        IsPageOpen = true;
        if (writes && AutoexecTexts.NeedsPermission(_installations.Capabilities.Config))
        {
            _asked = () => OrderAsync(order, writes: false);
            AsksPermission = true;
            Dispatcher.UIThread.Post(Show);
            return;
        }

        _ordering++;
        try
        {
            await order();
        }
        finally
        {
            _ordering--;
            Show();
        }
    }

    private void StopAsking()
    {
        _asked = null;
        AsksPermission = false;
        PermissionFailure = null;
        Performance.StopAsking();
    }

    private void OnSwitched(CommandRow row)
    {
        if (row.IsOn)
        {
            _held.Remove(row.Name);
        }
        else if (Page == ConfigPage.On)
        {
            _held.Add(row.Name);
        }

        var isOn = row.IsOn;
        Loading = OrderAsync(() => _autoexec.EditAsync(isOn ? new TurnOn(row.Name, row.Value) : new TurnOff(row.Name)), writes: true);
    }

    private void OnValueChanged(CommandRow row)
    {
        var (name, value) = (row.Name, row.Value);
        Loading = OrderAsync(() => _autoexec.EditAsync(new SetValue(name, value)), writes: row.IsOn);
    }

    private void Add(CommandRow row)
    {
        row.Switched += OnSwitched;
        row.ValueChanged += OnValueChanged;
        _rows.Add(row.Name, row);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        var reading = _autoexec.Reading;
        var config = _installations.Capabilities.Config;
        CanEdit = _installations.Selected is not null && reading is { Rejection: null } && (config.IsAvailable || AutoexecTexts.NeedsPermission(config));
        if (_ordering == 0)
        {
            ShowChoices(reading);
        }

        Performance.Show(_ordering > 0);
        foreach (var row in _rows.Values)
        {
            row.CanEdit = CanEdit;
        }

        Search.Show();
        if (Setting is { } setting)
        {
            Performance.ShowSetters(setting);
        }

        ShowGroups();
        ShowRows();
        ShowPermission();
        ShowState();
        ShowFile(reading);
    }

    private void ShowPermission() => ShowsPermission = AsksPermission
        || (!_declined && _installations.Selected is not null && AutoexecTexts.NeedsPermission(_installations.Capabilities.Config)
            && (Performance.HasChosen || _autoexec.Reading?.Choices.Any(choice => choice.IsOn) == true));

    private void ShowChoices(AutoexecReading? reading)
    {
        var choices = reading?.Choices ?? [];
        var chosen = choices.ToDictionary(choice => choice.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _rows.Values.Where(row => row.IsCustom && !chosen.ContainsKey(row.Name)).ToList())
        {
            gone.Switched -= OnSwitched;
            gone.ValueChanged -= OnValueChanged;
            _rows.Remove(gone.Name);
        }

        IReadOnlyList<string> own = [.. choices.Select(choice => choice.Name).Where(name => AutoexecCatalog.Find(name) is null)];
        var isOther = !own.SequenceEqual(_customNames);
        _customNames = own;
        foreach (var choice in choices.Where(choice => !_rows.ContainsKey(choice.Name)))
        {
            Add(new CommandRow(null, choice.Name, RemoveCommand));
        }

        var isWritten = reading?.Text.Any(line => line.IsOurs) == true;
        foreach (var row in _rows.Values)
        {
            var choice = chosen.GetValueOrDefault(row.Name);
            row.Show(choice is { IsOn: true }, choice?.Value);
            row.Repeated = choice is not { IsOn: true } ? null
                : reading!.RepeatedAfter.Contains(row.Name) ? Strings.Config_OtherLineWins
                : isWritten && reading.RepeatedBefore.Contains(row.Name) ? Strings.Config_AlsoByHand
                : null;
        }

        if (isOther)
        {
            Search.Refresh();
            if (Found is { Command.IsCustom: true } gone && !_rows.ContainsKey(gone.Setting.Code))
            {
                IsPageOpen &= !IsOneColumn;
                Found = null;
            }
        }
    }

    private void ShowGroups()
    {
        var hasCustom = _customNames.Count > 0;
        if (hasCustom && !Groups.Contains(_custom))
        {
            Groups.Add(_custom);
            if (Page == ConfigPage.Custom)
            {
                Turn(Page);
            }
        }
        else if (!hasCustom && Groups.Contains(_custom))
        {
            if (Page == ConfigPage.Custom)
            {
                Turn(ConfigPage.Performance);
            }

            Groups.Remove(_custom);
        }

        foreach (var group in Groups)
        {
            var rows = Of(group.Page).ToList();
            var on = rows.Count(row => row.IsOn);
            group.Context = on == 0 ? Strings.Config_NoneOn : on == 1 ? Strings.Config_OneOn : Localized.Format(Strings.Config_CountOn, on);
            group.Count = group.Page == ConfigPage.On ? null : Formats.Count(rows.Count);
        }
    }

    private void ShowRows()
    {
        List<CommandRow> now = IsGroupPage ? [.. Of(Page)] : [];
        for (var at = Rows.Count - 1; at >= 0; at--)
        {
            if (!now.Contains(Rows[at]))
            {
                Rows.RemoveAt(at);
            }
        }

        for (var at = 0; at < now.Count; at++)
        {
            if (at == Rows.Count || Rows[at] != now[at])
            {
                Rows.Insert(at, now[at]);
            }
        }

        var on = _rows.Values.Count(row => row.IsOn);
        IsEmpty = Page == ConfigPage.On && now.Count == 0;
        ShowsTurnAllOff = Page == ConfigPage.On && on > 0;
        TurnAllOffHint = on == 1 ? Strings.Config_TurnOneOffHint : Localized.Format(Strings.Config_TurnAllOffHint, on);
    }

    private void ShowState()
    {
        var preset = CommunityConfig;
        var isOnlyRead = Setting is { Setting.Home: SettingHome.Presets };
        (StateTone, StateText, CanRetry) = isOnlyRead ? Performance.FileState ?? (ConfigTone.Info, null, false) : IsGameInfo ? Performance.StateOf(preset) : _file.State;
        CanRetry &= !ShowsPermission;
        var question = isOnlyRead ? null : IsGameInfo ? Performance.QuestionOf(preset) : _file.Question;
        (DecisionText, MineText, TheirsText) = (question?.Text, question?.Mine, question?.Theirs);
        (CanAnswer, DecisionHint) = IsGameInfo ? (Performance.CanAnswer, Performance.QuestionHintOf(preset)) : (true, null);
        KeptText = isOnlyRead ? null : IsGameInfo ? Performance.KeptText : _file.KeptText;
    }

    private void ShowFile(AutoexecReading? reading)
    {
        var lines = reading?.Outside.Sum(section => section.Lines.Count) ?? 0;
        HasOutside = lines > 0;
        OutsideText = lines == 0 ? Strings.Config_OutsideNone : lines == 1 ? Strings.Config_OutsideOneLine : Localized.Format(Strings.Config_OutsideLines, Formats.Count(lines));
        HasFile = reading?.FileExists == true;
        HasFolder = _installations.Selected is not null;
        IsFileMissing = reading is { FileExists: false };
        if (!ReferenceEquals(_shown, reading?.Text))
        {
            _shown = reading?.Text;
            TextLines = _shown ?? [];
            Outside = [.. (reading?.Outside ?? []).Select(section => new OutsideSection(AutoexecTexts.Owner(section.Owner), [.. section.Lines.Select(line => line.Text)]))];
            CopiedText = null;
        }
    }

    private IEnumerable<CommandRow> Of(ConfigPage page) => page switch
    {
        ConfigPage.On => Ordered().Where(row => row.IsOn || (Page == ConfigPage.On && _held.Contains(row.Name))),
        ConfigPage.Custom => Custom(),
        _ => AutoexecCatalog.All.Where(command => PageOf(command.Category) == page).Select(command => _rows[command.Name]),
    };

    private IEnumerable<CommandRow> Ordered() => AutoexecCatalog.All.Select(command => _rows[command.Name]).Concat(Custom());

    private IEnumerable<CommandRow> Custom() => _customNames.Select(name => _rows[name]);

    internal static ConfigPage PageOf(AutoexecCategory category) => _categories[(int)category];

    private string? FolderOf() => IsGameInfo ? Performance.Folder : _file.Folder;
}
