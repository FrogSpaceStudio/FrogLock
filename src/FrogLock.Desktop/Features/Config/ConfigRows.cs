using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public enum ConfigTone
{
    Saved,
    Saving,

    Failed,

    Info,
}

public enum ConfigPage
{
    On,
    Performance,
    Interface,
    Network,
    Sound,
    Mouse,
    Camera,

    Custom,

    Outside,

    Text,

    EngineCamera,
    EngineShadows,
    EngineLighting,
    EngineCombat,
    EngineTextures,
    EngineWorld,
    EngineMenus,

    EngineAdvanced,
}

internal sealed record CommunityConfigPlace(string? Id, ConfigOrigin? From = null);

internal sealed record ConfigOrigin(ConfigSection Tab, object? Page = null, string? Typed = null);

public enum ConfigSection
{
    Commands,

    Engine,

    Presets,
}

public sealed record ConfigTab(ConfigSection Section, string Name);

public sealed partial class ConfigGroup(ConfigPage page, string name) : ObservableObject
{
    public ConfigPage Page { get; } = page;

    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Context { get; set; } = "";

    [ObservableProperty]
    public partial string? Count { get; set; }

    public string Spoken => Page >= ConfigPage.EngineCamera ? $"{Name}. {Context}" : Localized.Format(Strings.Config_GroupSpoken, Name, Context);
}

public sealed record ValueOption(string Value, string Text);

public abstract partial class ValueRow : ObservableObject
{
    private bool _showing;

    public string Value { get; protected set; } = "";

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    public partial string ValueText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note), nameof(IsWrong))]
    public partial string? Problem { get; private set; }

    public virtual string? Note => Problem;

    public bool IsWrong => Problem is not null;

    protected virtual bool IsTyped => true;

    protected virtual bool CanBeEmpty => false;

    protected abstract string RangeText { get; }

    protected abstract (decimal Min, decimal Max, decimal Step)? Steps { get; }

    public void Show(bool isOn, string? value)
    {
        _showing = true;
        try
        {
            IsOn = isOn;
            if (value is not null && value != Value)
            {
                Value = value;
                ResetValue();
            }
        }
        finally
        {
            _showing = false;
        }
    }

    public void CommitValue()
    {
        if (!IsTyped || !CanEdit)
        {
            return;
        }

        var typed = ValueText.Trim();
        if (typed == Shown(Value) || (typed.Length == 0 && !CanBeEmpty))
        {
            ResetValue();
            return;
        }

        if (Read(typed) is not { } value)
        {
            Problem = RangeText;
            return;
        }

        var changed = value != Value;
        Value = value;
        ResetValue();
        if (changed)
        {
            OnValueChanged();
        }
    }

    public bool Step(int steps)
    {
        if (Steps is not { } number || !CanEdit)
        {
            return false;
        }

        var from = decimal.TryParse(Read(ValueText.Trim()) ?? Value, CultureInfo.InvariantCulture, out var current) ? current : number.Min;
        ValueText = Shown(Math.Clamp(from + (steps * number.Step), number.Min, number.Max).ToString(CultureInfo.InvariantCulture));
        CommitValue();
        return true;
    }

    public virtual void ResetValue()
    {
        Problem = null;
        ValueText = Shown(Value);
    }

    protected abstract string? Read(string typed);

    protected virtual string Shown(string value) => AutoexecTexts.Number(value);

    protected abstract void OnSwitched();

    protected abstract void OnValueChanged();

    partial void OnIsOnChanged(bool value)
    {
        if (!_showing)
        {
            OnSwitched();
        }
    }

    partial void OnValueTextChanged(string value)
    {
        if (Problem is not null && Read(value.Trim()) is not null)
        {
            Problem = null;
        }
    }
}

public sealed partial class CommandRow : ValueRow
{
    private readonly AutoexecCommand? _command;

    public CommandRow(AutoexecCommand? command, string name, IRelayCommand<CommandRow>? remove = null)
    {
        _command = command;
        Name = name;
        Remove = remove;
        Value = command?.Suggested ?? "";
        ValueText = Shown(Value);
        if (command is not null)
        {
            (Title, What) = AutoexecTexts.Of(command.Name) ?? (command.Name, "");
            StockText = AutoexecTexts.Stock(command);
            Unit = AutoexecTexts.Unit(command);
            Options = command.Kind switch
            {
                AutoexecSwitch either => [Option(either.On), Option(either.Off)],
                AutoexecOptions options => [.. options.Values.Select(Option)],
                _ => [],
            };
            SelectedOption = Options.FirstOrDefault(option => option.Value == Value);
        }
        else
        {
            Title = name;
        }

        ValueOption Option(string value) => new(value, AutoexecTexts.Value(command, value));
    }

    public event Action<CommandRow>? Switched;

    public event Action<CommandRow>? ValueChanged;

    public string Name { get; }

    public string ShownName => ConVarTexts.Breakable(Name);

    public string Title { get; }

    public string? What { get; }

    public string? StockText { get; }

    public string? Unit { get; }

    public IRelayCommand<CommandRow>? Remove { get; }

    public bool IsCustom => _command is null;

    public bool HasOptions => Options.Count > 0;

    public IReadOnlyList<ValueOption> Options { get; } = [];

    public string ShownValue => _command is not null ? AutoexecTexts.Value(_command, Value) : Value.Length == 0 ? "\"\"" : Value;

    public string SwitchName => Localized.Format(Strings.Config_WriteCommand, Title);

    public string ValueName => Localized.Format(Strings.Config_ValueOf, Title);

    public string RemoveName => Localized.Format(Strings.Config_RemoveCommand, Title);

    [ObservableProperty]
    public partial ValueOption? SelectedOption { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial string? Repeated { get; set; }

    public override string? Note => Problem ?? Repeated;

    protected override bool IsTyped => !HasOptions;

    protected override bool CanBeEmpty => IsCustom;

    protected override string RangeText => _command is null ? Strings.Config_CustomNotOne : AutoexecTexts.Range(_command);

    protected override (decimal Min, decimal Max, decimal Step)? Steps => _command?.Kind is AutoexecNumber number ? (number.Min, number.Max, number.Step) : null;

    public override void ResetValue()
    {
        base.ResetValue();
        SelectedOption = Options.FirstOrDefault(option => option.Value == Value);
    }

    protected override string? Read(string typed) => _command is not null ? AutoexecValues.Normalize(_command, typed)
        : CustomCommand.TryParse(new AutoexecChoice(Name, typed, IsOn: true).Line, out var choice) == CustomCommandProblem.None ? choice!.Value
        : null;

    protected override string Shown(string value) => _command is null ? value : base.Shown(value);

    protected override void OnSwitched() => Switched?.Invoke(this);

    protected override void OnValueChanged() => ValueChanged?.Invoke(this);

    partial void OnSelectedOptionChanged(ValueOption? value)
    {
        if (value is not null && value.Value != Value)
        {
            Value = value.Value;
            ValueChanged?.Invoke(this);
        }
    }
}

public sealed record OutsideSection(string Title, IReadOnlyList<string> Lines);
