using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class CommunityConfigRow : ObservableObject
{
    public CommunityConfigRow(PerformanceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        (Config, Id, Name, Level) = (config, config.Id, config.Name, config.Level);
        Context = Localized.Format(Strings.Config_ByStep, config.Author, ConVarTexts.Step(config.Level));
    }

    public CommunityConfigRow(string? gone)
    {
        (Id, Name) = (gone, gone ?? Strings.Config_NoConfig);
        Context = gone is null ? Strings.Config_NoConfigContext : Strings.Config_NotInCatalog;
    }

    public PerformanceConfig? Config { get; }

    public string? Id { get; }

    public string Name { get; }

    public string Context { get; }

    public int Level { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken), nameof(ShownContext), nameof(ShowsInUse))]
    public partial bool IsInUse { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken), nameof(ShownContext), nameof(ShowsInUse), nameof(MatchesText))]
    public partial int? Matches { get; private set; }

    public string? MatchesText => Matches is { } count ? Formats.Count(count) : null;

    public bool ShowsInUse => IsInUse && Matches is null;

    public string ShownContext => IsInUse && Matches is not null ? $"{Context} · {Strings.Config_InUse}" : Context;

    public string Spoken => string.Join(". ", new[]
    {
        Name, Context, IsInUse ? Strings.Config_InUse : null, MatchesText is { } matches ? Localized.Format(Strings.Config_MatchesSpoken, matches) : null,
    }.OfType<string>());

    internal void Filter(string text) =>
        Matches = Config is null || string.IsNullOrWhiteSpace(text) ? null : ConfigSearch.Matching(Config.Values.Select(value => value.Name), text).Count;
}

public sealed record ConVarHeading(string Name);

public partial class ConVarRow : ObservableObject
{
    public ConVarRow(string name, string? stock, string value, string? reason = null)
    {
        var kind = PerformanceCatalog.Find(name)?.Kind ?? ConVarKind.Unknown;
        Name = name;
        Found = new FoundText(name, "", "");
        Title = ConVarNames.Of(name);
        AuthorValue = value;
        Stock = stock is null ? "" : Say(stock);
        Value = Say(value);
        Reason = reason;

        string Say(string number) => EngineSettings.Find(name) is { } setting ? EngineTexts.ValueInPresets(setting, number) : ConVarTexts.Value(kind, number);
    }

    public string Name { get; }

    [ObservableProperty]
    public partial FoundText Found { get; set; }

    public string? Title { get; }

    public string Stock { get; }

    public string Value { get; }

    internal string AuthorValue { get; }

    public string? Reason { get; }

    [ObservableProperty]
    public partial string? Note { get; set; }

    public event Action<ConVarRow>? Toggled;

    [ObservableProperty]
    public partial string NowText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsOwn { get; private set; }

    public string ToggleName => $"{Localized.Format(Strings.Config_ChangeSetting, Title ?? Name)}. {NowText}";

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial EngineRow? Choice { get; internal set; }

    internal void ShowNow(string value, bool isOwn)
    {
        (NowText, IsOwn) = (isOwn ? Localized.Format(Strings.Config_Yours, value) : value, isOwn);
        OnPropertyChanged(nameof(ToggleName));
    }

    partial void OnIsOpenChanged(bool value) => Toggled?.Invoke(this);
}

public sealed partial class ConVarSwitchRow(string name, string? stock, string value) : ConVarRow(name, stock, value)
{
    private bool _showing;

    public event Action<ConVarSwitchRow>? Switched;

    public string SwitchName => Title ?? Name;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    public partial bool CanSwitch { get; set; }

    public bool IsSetElsewhere { get; set; }

    public void Show(bool isOn)
    {
        _showing = true;
        IsOn = isOn;
        _showing = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_showing)
        {
            Switched?.Invoke(this);
        }
    }
}

public sealed class ConVarChangeRow
{
    public ConVarChangeRow(ConVarChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var kind = PerformanceCatalog.Find(change.Name)?.Kind ?? ConVarKind.Unknown;
        Name = change.Name;
        Before = Shown(change.Before);
        After = Shown(change.After);

        string Shown(string? value) => value is null ? Strings.Config_NotSet : ConVarTexts.Value(kind, value);
    }

    public string Name { get; }

    public string ShownName => ConVarTexts.Breakable(Name);

    public string Before { get; }

    public string After { get; }
}

public sealed class ConfigUpdates(bool isPlayers, IReadOnlyList<ConVarChange> changes, int folded)
{
    public bool IsPlayers { get; } = isPlayers;

    public string Title { get; } = isPlayers ? Strings.Config_OwnValues : Strings.Config_ConfigChanged;

    public string Body { get; } = isPlayers ? Strings.Config_OwnValuesBody : Strings.Config_ConfigChangedBody;

    public string AfterColumn { get; } = isPlayers ? Strings.Config_ColumnAuthor : Strings.Config_ColumnAfter;

    public string UpdateText { get; } = isPlayers ? Strings.Config_BackToAuthors : Strings.Config_Update;

    public FoldedRows Rows { get; } =
        new(isPlayers ? Strings.Config_OwnValues : Strings.Config_ConfigChanged, [.. changes.Select(change => new ConVarChangeRow(change))], folded);
}

public sealed partial class FoldedRows : ObservableObject
{
    private readonly string _title;
    private readonly IReadOnlyList<object> _all;
    private readonly IReadOnlyList<object> _first;
    private readonly int _count;
    private readonly Action? _seeAll;

    public FoldedRows(string title, IReadOnlyList<object> all, int folded)
    {
        _title = title;
        _all = all;
        _count = all.Count(row => row is not ConVarHeading);
        CanToggle = _count > folded;
        var left = folded;
        _first = CanToggle ? [.. all.TakeWhile(row => row is ConVarHeading ? left > 0 : left-- > 0)] : all;
    }

    public FoldedRows(string title, IReadOnlyList<object> found, int count, Action seeAll)
        : this(title, found, int.MaxValue) => (_count, _seeAll, CanToggle) = (count, seeAll, true);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Shown), nameof(ToggleText), nameof(ToggleName))]
    public partial bool IsOpen { get; private set; }

    public IReadOnlyList<object> Shown => IsOpen ? _all : _first;

    public bool CanToggle { get; }

    public string ToggleText => IsOpen ? Strings.Config_SeeFewer : Localized.Format(Strings.Config_SeeAll, Formats.Count(_count));

    public string ToggleName => $"{_title}. {ToggleText}";

    [RelayCommand]
    private void Toggle()
    {
        if (_seeAll is not null)
        {
            _seeAll();
        }
        else
        {
            IsOpen = !IsOpen;
        }
    }
}
