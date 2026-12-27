using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

internal sealed record ConfigSurroundings(bool CanChange, bool IsReadOnly, IReadOnlyDictionary<string, string> Engine, IReadOnlyDictionary<string, string> FromPreset, IReadOnlySet<string> Autoexec, bool IsOrdering);

public sealed partial class CommunityConfigViewModel : ObservableObject
{
    private const int FoldedChanges = 8;
    private const int FoldedLeftOut = 4;
    private const int FoldedUpdates = 5;

    private readonly ConVarsState _conVars;
    private readonly Action<Func<Task>, bool> _order;
    private readonly Func<string, string, EngineRow> _choiceOf;
    private readonly Func<Uri, Task<bool>> _openLink;
    private readonly List<ConVarRow> _written = [];
    private readonly Dictionary<string, string> _authors = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<object> _all = [];
    private readonly IReadOnlyList<ConVarRow> _leftOut = [];
    private readonly Action _clearSearch;
    private IReadOnlyList<ConVarChange> _changes = [];

    private IReadOnlyList<string> _turnedOff = [];
    private bool _showing;

    internal CommunityConfigViewModel(CommunityConfigRow row, ConVarsState conVars, Action<Func<Task>, bool> order, Func<string, string, EngineRow> choiceOf, Func<Uri, Task<bool>> openLink, Action clearSearch)
    {
        (Id, Name, Config) = (row.Id, row.Name, row.Config);
        _conVars = conVars;
        _order = order;
        _choiceOf = choiceOf;
        _openLink = openLink;
        _clearSearch = clearSearch;
        if (Config is not { } config)
        {
            Body = Id is null ? Strings.Config_NoConfigBody : Strings.Config_NotInCatalogBody;
            return;
        }

        var contents = PerformanceContents.Of(config);
        var ignored = contents.NotWritten.Count(left => left.Reason == NotWrittenReason.Ignored);
        var gone = contents.NotWritten.Count(left => left.Reason == NotWrittenReason.Gone);
        Origin = Localized.Format(Strings.Config_Origin, config.Author, config.Repository, config.License);
        Figures =
        [
            Figure(config.Values.Count + config.EngineLines, Strings.Config_FigureAuthor),
            Figure(contents.Written.Count, Strings.Config_FigureApplied),
            Figure(contents.Optional.Count, Strings.Config_FigureCamera),
            Figure(ignored, Strings.Config_FigureIgnored),
            Figure(gone, Strings.Config_FigureGone),
            Figure(contents.NotWritten.Count - ignored - gone + config.EngineLines, Strings.Config_FigureOutside),
        ];

        foreach (var value in contents.Written)
        {
            _authors[value.Name] = value.Value;
        }

        List<object> changes = [];
        foreach (var category in contents.Written.GroupBy(value => PerformanceCatalog.Find(value.Name)!.Category).OrderBy(group => group.Key))
        {
            List<ConVarRow> rows = [.. category.Select(value => new ConVarRow(value.Name, PerformanceCatalog.Find(value.Name)!.Stock, value.Value)).OrderBy(IsUnnamed)];
            _written.AddRange(rows);
            changes.Add(new ConVarHeading(ConVarTexts.Category(category.Key)));
            changes.AddRange(rows);
        }

        _all = changes;
        Optional = [.. contents.Optional.Select(value => new ConVarSwitchRow(value.Name, PerformanceCatalog.Find(value.Name)!.Stock, value.Value)).OrderBy(IsUnnamed)];
        foreach (var choice in Optional)
        {
            choice.Switched += changed => Turn([changed.Name], changed.IsOn);
        }

        foreach (var value in _written.Concat(Optional))
        {
            value.Toggled += Unfold;
        }

        _leftOut = [.. contents.NotWritten.OrderBy(left => left.Reason).ThenBy(left => ConVarNames.Of(left.Setting.Name) is null)
            .Select(left => new ConVarRow(left.Setting.Name, null, left.Setting.Value, ConVarTexts.Reason(left.Reason, PerformanceCatalog.Find(left.Setting.Name)!.IgnoredSince)))];
        EngineText = Localized.Format(Strings.Config_EngineLines, Formats.Count(config.EngineLines));
        Filter("");

        static StatsFigure Figure(int count, string label) => new(Formats.Count(count), label);

        static bool IsUnnamed(ConVarRow row) => row.Title is null;
    }

    public string? Id { get; }

    public string Name { get; }

    public PerformanceConfig? Config { get; }

    public bool HasConfig => Config is not null;

    public string? Body { get; }

    public string? Origin { get; }

    public IReadOnlyList<StatsFigure> Figures { get; } = [];

    [ObservableProperty]
    public partial FoldedRows? Changes { get; private set; }

    [ObservableProperty]
    public partial string ChangesText { get; private set; } = "";

    [ObservableProperty]
    public partial bool ShowsReset { get; private set; }

    internal EngineRow? Choice { get; private set; }

    public IReadOnlyList<ConVarSwitchRow> Optional { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ConVarSwitchRow> ShownOptional { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasOptional { get; private set; }

    [ObservableProperty]
    public partial FoldedRows? LeftOut { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OptionalToggleText), nameof(OptionalToggleName), nameof(ShowsOptionalRows))]
    public partial bool IsFiltered { get; private set; }

    [ObservableProperty]
    public partial RichText? ChangesFound { get; private set; }

    [ObservableProperty]
    public partial RichText? OptionalFound { get; private set; }

    [ObservableProperty]
    public partial RichText? LeftOutFound { get; private set; }

    [ObservableProperty]
    public partial string? NothingFound { get; private set; }

    public string? EngineText { get; }

    [ObservableProperty]
    public partial string? Tag { get; private set; }

    [ObservableProperty]
    public partial bool IsInUse { get; private set; }

    [ObservableProperty]
    public partial string? CatalogText { get; private set; }

    [ObservableProperty]
    public partial string? OtherText { get; private set; }

    [ObservableProperty]
    public partial bool ShowsApply { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(ApplyAfterNoticeCommand), nameof(UpdateCommand))]
    public partial bool CanApply { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial bool CanReset { get; private set; }

    [ObservableProperty]
    public partial bool ShowsRemove { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial bool CanRemove { get; private set; }

    [ObservableProperty]
    public partial bool AsksFirst { get; private set; }

    [ObservableProperty]
    public partial string? ByHandText { get; private set; }

    [ObservableProperty]
    public partial ConfigUpdates? Updates { get; private set; }

    [ObservableProperty]
    public partial bool IsOptionalOn { get; set; }

    [ObservableProperty]
    public partial bool CanSwitchOptional { get; private set; }

    [ObservableProperty]
    public partial string? OptionalText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OptionalToggleText), nameof(OptionalToggleName), nameof(ShowsOptionalRows))]
    public partial bool ShowsOptional { get; set; }

    public bool ShowsOptionalRows => ShowsOptional || IsFiltered;

    public string OptionalToggleText => IsFiltered ? Localized.Format(Strings.Config_SeeAll, Formats.Count(Optional.Count)) : ShowsOptional ? Strings.Config_SeeFewer : Strings.Config_OneByOne;

    public string OptionalToggleName => $"{Strings.Config_CameraTitle}. {OptionalToggleText}";

    [ObservableProperty]
    public partial string? Address { get; private set; }

    internal void Show(ConVarsReading? reading, ConfigSurroundings now)
    {
        var chosen = reading?.Config;
        var other = chosen is not null && chosen.Id != Id ? PerformanceCatalog.FindConfig(chosen.Id)?.Name ?? chosen.Id : null;
        IsInUse = reading is not null && chosen?.Id == Id;
        AsksFirst &= !IsInUse;
        Tag = IsInUse ? Strings.Config_InUse : Config is null ? null : ConVarTexts.Step(Config.Level);
        OtherText = other is null ? null : Localized.Format(HasConfig ? Strings.Config_Replaces : Strings.Config_NowInUse, other);
        CanApply = reading is not null && now is { CanChange: true, IsReadOnly: false };
        CanRemove = now.CanChange;
        ShowsApply = HasConfig && !IsInUse && !AsksFirst;
        ShowsRemove = chosen is not null && (IsInUse || Id is null);
        if (Config is null)
        {
            return;
        }

        CatalogText = reading?.GameVersion is { } version && version > PerformanceCatalog.GameVersion
            ? Localized.Format(Strings.Config_CatalogOlder, PerformanceCatalog.GameVersion, version)
            : Localized.Format(Strings.Config_CatalogVersion, PerformanceCatalog.GameVersion);
        ShowUpdates(IsInUse ? reading : null);
        ShowNotes(reading, now);
        ShowOptional(IsInUse ? chosen : null, now);
    }

    internal void Filter(string text)
    {
        if (Config is null)
        {
            return;
        }

        IsFiltered = !string.IsNullOrWhiteSpace(text);
        foreach (var row in _written.Concat(Optional).Concat(_leftOut))
        {
            row.Found = ConfigSearch.Mark(row.Name, text);
        }

        if (!IsFiltered)
        {
            Changes = new FoldedRows(Strings.Config_Changes, _all, FoldedChanges);
            (ShownOptional, HasOptional) = (Optional, true);
            LeftOut = new FoldedRows(Strings.Config_LeftOut, _leftOut, FoldedLeftOut);
            (ChangesFound, OptionalFound, LeftOutFound, NothingFound) = (null, null, null, null);
            return;
        }

        var matching = ConfigSearch.Matching(Config.Values.Select(value => value.Name), text);
        List<object> changes = [];
        ConVarHeading? heading = null;
        foreach (var row in _all)
        {
            if (row is ConVarHeading category)
            {
                heading = category;
            }
            else if (matching.Contains(((ConVarRow)row).Name))
            {
                if (heading is not null)
                {
                    changes.Add(heading);
                    heading = null;
                }

                changes.Add(row);
            }
        }

        var written = changes.Count(row => row is ConVarRow);
        List<ConVarRow> leftOut = [.. _leftOut.Where(row => matching.Contains(row.Name))];
        Changes = written == 0 ? null : new FoldedRows(Strings.Config_Changes, changes, _written.Count, _clearSearch);
        ShownOptional = [.. Optional.Where(row => matching.Contains(row.Name))];
        HasOptional = ShownOptional.Count > 0;
        LeftOut = leftOut.Count == 0 ? null : new FoldedRows(Strings.Config_LeftOut, leftOut, _leftOut.Count, _clearSearch);
        (ChangesFound, OptionalFound, LeftOutFound) = (Found(written, _written.Count), Found(ShownOptional.Count, Optional.Count), Found(leftOut.Count, _leftOut.Count));
        NothingFound = matching.Count == 0 ? Localized.Format(Strings.Config_NothingInPreset, text.Trim()) : null;

        RichText Found(int count, int all) =>
            RichText.Format(Strings.Config_MatchesOf, Formats.Count(count), RichText.Plain(Formats.Count(all)), RichText.Plain(text.Trim()));
    }

    internal void StopAsking() => NotNow();

    private void ShowNotes(ConVarsReading? reading, ConfigSurroundings now)
    {
        var entries = reading is null ? [] : IsInUse ? reading.ConfigByHand : reading.ByHandIn(Config!);
        var byHand = entries.DistinctBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        ByHandText = byHand.Count == 0 ? null : Localized.Format(Strings.Config_ByHandCount, Formats.Count(byHand.Count));
        foreach (var row in _written.Concat(Optional))
        {
            var isOwn = now.Engine.TryGetValue(row.Name, out var own);
            var isByHand = byHand.TryGetValue(row.Name, out var entry);
            string?[] notes =
            [
                isByHand ? ByHandNote(entry!, reading!.GameVersion) : null,
                EngineSettings.VideoMenu.Contains(row.Name) ? Strings.Config_InVideoMenu : null,
                now.Autoexec.Contains(row.Name) ? Strings.Config_AlsoInAutoexec : null,
            ];
            row.Note = notes.Any(note => note is not null) ? string.Join(' ', notes.Where(note => note is not null)) : null;
            if (row is ConVarSwitchRow choice)
            {
                choice.IsSetElsewhere = isByHand || isOwn;
            }

            row.ShowNow(
                isByHand ? entry!.Value is { } line ? Say(row, line) : "{ }" : isOwn ? own! : now.FromPreset.TryGetValue(row.Name, out var preset) ? Say(row, preset) : row.Stock,
                isOwn && !isByHand);
        }

        var changed = _written.Count(row => row.IsOwn);
        ShowsReset = IsInUse && changed > 0 && Updates is not { IsPlayers: true };
        CanReset = now.CanChange;
        ChangesText = string.Join(" · ", new[]
        {
            Localized.Format(Strings.Config_NumberOfSettings, Formats.Count(_written.Count)),
            changed > 0 ? ConVarTexts.ChangedByYou(changed) : IsInUse ? Strings.Config_AllAuthors : null,
        }.OfType<string>());

        static string Say(ConVarRow row, string value) => EngineTexts.ValueInPresets(EngineSettings.Find(row.Name)!, value);
    }

    private void Unfold(ConVarRow row)
    {
        if (row.IsOpen)
        {
            foreach (var other in _written.Concat(Optional).Where(other => other != row && other.IsOpen))
            {
                other.IsOpen = false;
            }

            Choice = _choiceOf(row.Name, row.AuthorValue);
            row.Choice = Choice;
        }
        else
        {
            row.Choice = null;
            Choice = null;
        }
    }

    private string ByHandNote(ConVarEntry entry, int? gameVersion) =>
        ConVarTexts.ByHand(entry, Config!.Values.First(value => string.Equals(value.Name, entry.Name, StringComparison.OrdinalIgnoreCase)).Value, gameVersion);

    private void ShowOptional(ChosenConfig? inUse, ConfigSurroundings now)
    {
        var on = (inUse?.Values ?? []).Where(value => value.IsOn).Select(value => value.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var canSwitch = IsInUse && now.CanChange;
        foreach (var row in Optional)
        {
            if (!now.IsOrdering)
            {
                row.Show(on.Contains(row.Name));
            }

            row.CanSwitch = canSwitch && (row.IsOn || (!row.IsSetElsewhere && !now.IsReadOnly));
        }

        CanSwitchOptional = canSwitch && Optional.Any(row => row.CanSwitch);
        OptionalText = IsInUse ? Localized.Format(Strings.Config_CameraOn, Formats.Count(Optional.Count(row => row.IsOn)), Formats.Count(Optional.Count)) : null;
        _showing = true;
        IsOptionalOn = Optional.Any(row => row.IsOn) && Optional.All(row => row.IsOn || row.IsSetElsewhere || now.IsReadOnly);
        _showing = false;
    }

    private void ShowUpdates(ConVarsReading? reading)
    {
        var stored = reading?.Config;
        var isPlayers = stored is not null && stored.Commit == Config?.Commit;
        List<ConVarChange> off = isPlayers
            ? [.. stored!.Values.Where(value => !value.IsOn && _authors.ContainsKey(value.Name)).Select(value => new ConVarChange(value.Name, null, _authors[value.Name]))]
            : [];
        _turnedOff = [.. off.Select(change => change.Name)];
        IReadOnlyList<ConVarChange> changes = [.. (reading?.CatalogChanges ?? []).Where(change => !_turnedOff.Contains(change.Name)), .. off];
        if (!changes.SequenceEqual(_changes) || Updates?.IsPlayers != isPlayers)
        {
            _changes = changes;
            Updates = changes.Count == 0 ? null : new ConfigUpdates(isPlayers, changes, FoldedUpdates);
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (_conVars.Reading is { HasAppliedBefore: false })
        {
            ShowsApply = false;
            AsksFirst = true;
        }
        else
        {
            Order();
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyAfterNotice()
    {
        NotNow();
        Order();
    }

    [RelayCommand]
    private void NotNow()
    {
        ShowsApply |= AsksFirst;
        AsksFirst = false;
    }

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        SettingOrder[] orders = [.. _written.Where(row => row.IsOwn).Select(row => new SettingOrder(row.Name, null))];
        _order(() => _conVars.EditAsync(orders), true);
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Update() => Order();

    private void Order()
    {
        var turnedOff = _turnedOff;
        _order(() =>
        {
            var applied = _conVars.ApplyConfigAsync(Id!);
            return turnedOff.Count == 0 ? applied : Task.WhenAll(applied, _conVars.TurnValuesAsync(turnedOff, isOn: true));
        }, true);
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => _order(_conVars.RemoveConfigAsync, true);

    [RelayCommand]
    private void ToggleOptional()
    {
        if (IsFiltered)
        {
            ClearSearch();
        }
        else
        {
            ShowsOptional = !ShowsOptional;
        }
    }

    [RelayCommand]
    private void ClearSearch() => _clearSearch();

    [RelayCommand]
    private async Task OpenLinkAsync()
    {
        if (Config is { Link: { } link })
        {
            Address = await _openLink(link) ? null : link.AbsoluteUri;
        }
    }

    partial void OnIsOptionalOnChanged(bool value)
    {
        if (!_showing)
        {
            Turn([.. Optional.Where(row => row.IsOn != value && (row.IsOn || !row.IsSetElsewhere)).Select(row => row.Name)], value);
        }
    }

    private void Turn(IReadOnlyList<string> names, bool isOn) => _order(() => _conVars.TurnValuesAsync(names, isOn), true);
}
