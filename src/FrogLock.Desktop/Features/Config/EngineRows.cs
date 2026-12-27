using System.Collections.Frozen;
using System.Globalization;
using Avalonia.Collections;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public sealed record EngineSection(ConfigPage Page, string Name, IReadOnlyList<EngineRow> Rows);

public sealed partial class EngineOption(string? value, string text) : ObservableObject
{
    public string? Value { get; } = value;

    [ObservableProperty]
    public partial string Text { get; set; } = text;

    [ObservableProperty]
    public partial string Spoken { get; set; } = text;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }
}

public sealed partial class EngineRow : ValueRow
{
    private static readonly FrozenDictionary<string, int> _presets = PerformanceCatalog.Configs
        .SelectMany(config => config.Values.Select(value => value.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        .CountBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly bool _isInPreset;
    private readonly EngineOption _stock = new(null, Strings.Config_Default);

    private readonly EngineOption? _back;
    private readonly IReadOnlyList<EngineOption> _values;
    private readonly EngineOption? _other;
    private EngineOption? _extra;
    private EngineOption _selected;

    private string? _preset;

    private bool _picksOther;

    private string? _foreign;

    public EngineRow(EngineSetting setting, string? author = null)
    {
        ArgumentNullException.ThrowIfNull(setting);
        Setting = setting;
        _isInPreset = author is not null;
        Title = _isInPreset ? ConVarNames.Of(setting.Name) ?? setting.Name : EngineTexts.Title(setting.Name);
        Value = IsFieldOfView ? FieldOfView.Suggested : setting.Fact.Stock!;
        ValueText = Shown(Value);
        IEnumerable<string> values = setting.Values;
        if (author is not null && setting.Accepts(author) && !setting.Fact.IsStock(author) && !setting.Values.Any(value => setting.Fact.IsSame(value, author)))
        {
            values = values.Append(author).OrderByDescending(EngineTexts.Number);
        }

        _values = [.. values.Select(value => new EngineOption(value, Say(value)))];
        _back = IsFieldOfView ? null : new EngineOption(setting.Fact.Stock, Localized.Format(Strings.Config_Stock, Say(setting.Fact.Stock!)));
        _other = IsFieldOfView || (setting.Fact.Kind == ConVarKind.Number && !EngineTexts.HasWords(setting) && (setting.Group is null || _isInPreset))
            ? new EngineOption(null, Strings.Config_Other) : null;
        _selected = _stock;
        ShowPreset(null);
        Arrange();
    }

    public event Action<EngineRow>? Chosen;

    public EngineSetting Setting { get; }

    public string Title { get; }

    public bool HasTitle => Title != Name;

    public string Name => Setting.Name;

    public string ShownName => ConVarTexts.Breakable(Name);

    public bool IsFieldOfView => Setting.Name == FieldOfView.Name;

    public string? What => Setting.Name switch
    {
        FieldOfView.Name => Strings.Config_FieldOfViewWhat,
        PerformanceContents.DarkensTheMap => Strings.Config_MayDarkenTheMap,
        var name when EngineSettings.VideoMenu.Contains(name) => Strings.Config_VideoMenuMayWin,
        _ => Setting.Fact.Class == ConVarClass.Development ? Strings.Config_Development : null,
    };

    public string Context => What ?? $"{Localized.Format(Strings.Config_Stock, Say(Setting.Fact.Stock!))} · "
        + Localized.Format(Strings.Config_SetByPresetsSpoken, _presets.GetValueOrDefault(Name), PerformanceCatalog.Configs.Count);

    public string Stock => IsFieldOfView ? Strings.Config_FieldOfViewStock : Localized.Format(Strings.Config_Stock, EngineTexts.Value(Setting, Setting.Fact.Stock!));

    public string ValueName => Localized.Format(Strings.Config_ValueOf, Title);

    public AvaloniaList<EngineOption> Options { get; } = [];

    public EngineOption SelectedOption
    {
        get => _selected;
        set
        {
            if (value is null)
            {
                Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(SelectedOption)));
            }
            else if (value != _selected)
            {
                var wasOn = IsOn;
                _picksOther = value == _other;
                IsOn = _picksOther ? wasOn || IsFieldOfView : value != _stock;
                Value = value.Value ?? (_picksOther ? _foreign : null) ?? Value;
                ResetValue();
                Select(value);
                if (_picksOther ? IsFieldOfView && !wasOn : wasOn || value != _stock)
                {
                    Chosen?.Invoke(this);
                }
            }
        }
    }

    public bool ShowsField => SelectedOption == _other;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial string? Source { get; set; }

    [ObservableProperty]
    public partial string State { get; set; } = "";

    internal bool IsChanged { get; private set; }

    internal bool IsFromPreset { get; private set; }

    public override string? Note => Problem ?? Source;

    protected override bool IsTyped => ShowsField;

    protected override string RangeText => Setting.Range switch
    {
        (int.MinValue, int.MaxValue) => Strings.Config_AnyNumber,
        (int.MinValue, var max) => Localized.Format(Strings.Config_AtMost, AutoexecTexts.Number(max)),
        (var min, int.MaxValue) => Localized.Format(Strings.Config_AtLeast, AutoexecTexts.Number(min)),
        var (min, max) => Localized.Format(Strings.Config_Range, AutoexecTexts.Number(min), AutoexecTexts.Number(max)),
    };

    protected override (decimal Min, decimal Max, decimal Step)? Steps =>
        (Setting.Range.Min, Setting.Range.Max, IsFieldOfView ? FieldOfView.Step : Setting.Values.Append(Setting.Fact.Stock!).All(value => decimal.IsInteger(EngineTexts.Number(value) ?? 0)) ? 1 : 0.1m);

    internal string ShownValue => _foreign ?? (_isInPreset ? Say(Value) : EngineTexts.Value(Setting, Value));

    internal string StockText => _stock.Text;

    internal void ShowChoice(bool isOn, string? value)
    {
        var known = !isOn && !IsFieldOfView ? _preset is not null && Setting.Accepts(_preset) ? _preset : Setting.Fact.Stock
            : value is not null && Setting.Accepts(value) ? value : null;
        _foreign = isOn && known is null ? value ?? "{ }" : null;
        _picksOther &= isOn || (!IsFieldOfView && !IsChanged);
        IsChanged = isOn;
        Show(isOn, known is null ? _picksOther ? _foreign : null : IsFieldOfView && FieldOfView.TryRead(known, out var number, out _) ? number : known);

        var match = _picksOther ? _other
            : !isOn ? _stock
            : _foreign is not null ? null
            : _values.Append(_back).FirstOrDefault(option => option?.Value is { } offered && Setting.Fact.IsSame(offered, Value)) ?? _other;
        if (match is not null)
        {
            _extra = null;
        }
        else if (_extra?.Value != (_foreign ?? Value))
        {
            _extra = new EngineOption(_foreign ?? Value, ShownValue) { IsEnabled = CanEdit };
        }

        Arrange(match ?? _extra);
    }

    private void Arrange(EngineOption? selected = null)
    {
        selected ??= _selected;
        var isBack = _preset is not null && !Setting.Fact.IsStock(_preset);
        List<EngineOption> now = [.. new[] { _stock, isBack || selected == _back ? _back : null }.Concat(_values.Where(option => option == selected || !Setting.Fact.IsSame(option.Value, _preset)))
            .Append(_other).Append(_extra).OfType<EngineOption>()];
        for (var at = 0; at < now.Count; at++)
        {
            if (!Options.Contains(now[at]))
            {
                Options.Insert(at == 0 ? 0 : Options.IndexOf(now[at - 1]) + 1, now[at]);
            }
        }

        Select(selected);
        for (var at = Options.Count - 1; at >= 0; at--)
        {
            if (!now.Contains(Options[at]))
            {
                Options.RemoveAt(at);
            }
        }
    }

    internal void ShowPreset(string? value)
    {
        _preset = value;
        IsFromPreset = value is not null;
        _stock.Text = value is null ? Strings.Config_Default : Localized.Format(Strings.Config_FromPresetValue, Say(value));
        _stock.Spoken = value is null ? Localized.Format(Strings.Config_Stock, _isInPreset ? Say(Setting.Fact.Stock!) : EngineTexts.Value(Setting, Setting.Fact.Stock!)) : _stock.Text;
    }

    internal void Enable(bool canChoose, bool canReset)
    {
        CanEdit = canChoose;
        foreach (var option in Options)
        {
            option.IsEnabled = option == _stock ? canReset : canChoose;
        }
    }

    protected override string? Read(string typed) => Setting.Read(typed);

    protected override void OnSwitched()
    {
    }

    protected override void OnValueChanged()
    {
        IsOn = true;
        IsChanged &= IsFieldOfView || !Setting.Fact.IsStock(Value);
        Chosen?.Invoke(this);
    }

    private string Say(string value) => _isInPreset ? EngineTexts.ValueInPresets(Setting, value) : EngineTexts.Option(Setting, value);

    private void Select(EngineOption option)
    {
        if (option != _selected)
        {
            _selected = option;
            OnPropertyChanged(nameof(SelectedOption));
            OnPropertyChanged(nameof(ShowsField));
        }
    }
}

public static class EngineTexts
{
    public static string Title(string name) => name switch
    {
        "citadel_camera_wobble_disable" => Strings.Config_CameraWobble,
        "citadel_melee_shake_amplitude" => Strings.Config_MeleeShake,
        "r_citadel_disable_particle_lights" => Strings.Config_ParticleLights,
        "r_light_sensitivity_mode" => Strings.Config_Flashes,
        "cl_ragdoll_limit" => Strings.Config_Ragdolls,
        "r_decals" => Strings.Config_Decals,
        "citadel_npc_disable_cockroaches" => Strings.Config_Cockroaches,
        "panorama_disable_blur" => Strings.Config_InterfaceBlur,
        "panorama_disable_box_shadow" => Strings.Config_MenuShadows,
        _ => ConVarNames.Of(name) ?? name,
    };

    public static string Group(EngineGroup group) => group switch
    {
        EngineGroup.Camera => Strings.Config_GroupCamera,
        EngineGroup.Shadows => Strings.Config_CategoryShadows,
        EngineGroup.Lighting => Strings.Config_GroupLighting,
        EngineGroup.Combat => Strings.Config_GroupCombat,
        EngineGroup.Textures => Strings.Config_CategoryTextures,
        EngineGroup.World => Strings.Config_GroupWorld,
        _ => Strings.Config_GroupMenus,
    };

    public static string Option(EngineSetting setting, string value)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return (setting.Name, value) switch
        {
            ("citadel_melee_shake_amplitude", "0") => Strings.Config_Remove,
            ("citadel_melee_shake_amplitude", "0.275") => Strings.Config_Half,
            _ when IsRemoved(setting, value) => Strings.Config_Remove,
            _ => Value(setting, value),
        };
    }

    public static bool HasWords(EngineSetting setting) => setting is { Name: "r_texturefilteringquality" or "r_grass_quality" };

    internal static decimal? Number(string value) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    public static string Value(EngineSetting setting, string value)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return (setting.Name, value) switch
        {
            _ when setting is { Group: null, Fact.Kind: ConVarKind.Switch } => ConVarTexts.Value(ConVarKind.Switch, value),
            ("r_light_sensitivity_mode", _) => setting.Fact.IsStock(value) ? Strings.Config_Yes : Strings.Config_Reduce,
            _ when setting.Fact.Kind == ConVarKind.Switch => IsRemoved(setting, value) ? Strings.Config_No : setting.Fact.IsStock(value) ? Strings.Config_Yes : value,
            ("r_texturefilteringquality", "0") => Strings.Config_Bilinear,
            ("r_texturefilteringquality", "1") => Strings.Config_Trilinear,
            ("r_texturefilteringquality", "2") => Localized.Format(Strings.Config_Anisotropic, 2),
            ("r_texturefilteringquality", "3") => Localized.Format(Strings.Config_Anisotropic, 4),
            ("r_texturefilteringquality", "4") => Localized.Format(Strings.Config_Anisotropic, 8),
            ("r_texturefilteringquality", "5") => Localized.Format(Strings.Config_Anisotropic, 16),
            ("r_grass_quality", "0") => Strings.Config_GrassNone,
            ("r_grass_quality", "1") => Strings.Config_GrassLow,
            ("r_grass_quality", "2") => Strings.Config_GrassMedium,
            ("r_grass_quality", "3") => Strings.Config_GrassHigh,
            ("r_grass_quality", "4") => Strings.Config_GrassUltra,
            ("r_texture_stream_max_resolution", _) when setting.Fact.IsStock(value) => Strings.Config_NoLimit,
            ("r_texture_stream_max_resolution", _) => Localized.Format(Strings.Config_Pixels, ConVarTexts.Value(setting.Fact.Kind, value)),
            ("citadel_death_ragdoll_duration", _) => Localized.Format(Strings.Config_Seconds, ConVarTexts.Value(setting.Fact.Kind, value)),
            ("minimap_update_rate_hz", _) => Localized.Format(Strings.Config_Hertz, ConVarTexts.Value(setting.Fact.Kind, value)),
            _ => ConVarTexts.Value(setting.Fact.Kind, value),
        };
    }

    public static string ValueInPresets(EngineSetting setting, string value)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return setting.Fact.Kind == ConVarKind.Switch ? ConVarTexts.Value(setting.Fact.Kind, value) : Value(setting, value);
    }

    private static bool IsRemoved(EngineSetting setting, string value) =>
        setting is { Group: not null, Name: not "r_light_sensitivity_mode", Fact.Kind: ConVarKind.Switch } && setting.Fact.IsSame(value, setting.Values[0]);
}
