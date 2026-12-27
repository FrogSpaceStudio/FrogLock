using System.Data.Common;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public enum SettingsSection
{
    General,
    Look,
    Game,
    Privacy,
    Storage,
    App,
}

public sealed partial class SettingsGroup(SettingsSection section, string title, string what, string note, string icon) : ObservableObject
{
    public SettingsSection Section => section;

    public string Title => title;

    public string What => what;

    public string Note => note;

    public string Icon => icon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Summary { get; internal set; } = "";

    [ObservableProperty]
    public partial bool NeedsAttention { get; internal set; }

    public string Spoken => $"{Title}. {Summary}";
}

public abstract partial class SettingItem(SettingsSection section, string title, string line, string keywords) : ObservableObject
{
    public SettingsSection Section => section;

    public string Title => title;

    public string Icon { get; init; } = "";

    public string? Heading { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Line { get; internal set; } = line;

    protected virtual string? Label => null;

    public string Spoken => string.Join(". ", new[] { Label, Line }.Where(text => !string.IsNullOrEmpty(text)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsMore), nameof(CanFoldMore))]
    public partial string? More { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsMore))]
    public partial bool IsMoreOpen { get; set; }

    public virtual bool IsMorePinned => false;

    public bool ShowsMore => More is not null && (IsMorePinned || IsMoreOpen);

    public bool CanFoldMore => More is not null && !IsMorePinned;

    public string MoreName => Localized.Format(Strings.Settings_MoreAbout, Title);

    public string Keywords => keywords;

    internal string Place { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    public bool Matches(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length > 0 && words.All(word =>
            new[] { Title, Line, More ?? "", Keywords, Place }.Any(text => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0));
    }

    [RelayCommand]
    private void ToggleMore() => IsMoreOpen = !IsMoreOpen;
}

public sealed record ChoiceOption(string Text)
{
    public object? Value { get; init; }
}

public enum ChoiceKind
{
    Switch,

    Segments,

    Previews,

    Menu,
}

public sealed partial class ChoiceSettingItem : SettingItem
{
    private readonly Func<int> _saved;
    private readonly Func<int> _inUse;
    private readonly Func<int, Task> _choose;
    private readonly Func<string?>? _notice;
    private readonly Func<string> _line;
    private readonly string? _lineWhenOff;
    private readonly string? _more;
    private bool _loading;

    private ChoiceSettingItem(SettingsSection section, string title, Func<string> line, string keywords, IReadOnlyList<ChoiceOption> options,
        bool requiresRestart, ChoiceKind kind, Func<int> saved, Func<int> inUse, Func<int, Task> choose, string? lineWhenOff = null, Func<string?>? notice = null,
        string? more = null)
        : base(section, title, "", keywords)
    {
        Options = options;
        RequiresRestart = requiresRestart;
        Kind = kind;
        _line = line;
        _lineWhenOff = lineWhenOff;
        _more = more;
        _saved = saved;
        _inUse = inUse;
        _choose = choose;
        _notice = notice;
        Refresh();
    }

    public IReadOnlyList<ChoiceOption> Options { get; }

    public bool RequiresRestart { get; }

    public ChoiceKind Kind { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOn), nameof(SpokenChoice))]
    public partial ChoiceOption? Selected { get; set; }

    public string SpokenChoice => Localized.Format(Strings.Filters_Named, Title, Selected?.Text);

    public bool IsOn
    {
        get => Kind == ChoiceKind.Switch && Selected == Options[1];
        set
        {
            if (Kind == ChoiceKind.Switch)
            {
                Selected = Options[value ? 1 : 0];
            }
        }
    }

    [ObservableProperty]
    public partial string? Pending { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    internal Task Saving { get; private set; } = Task.CompletedTask;

    public static ChoiceSettingItem For<T>(Setting<T> setting, CurrentSettings settings, UpdateSetting update, SettingsSection section,
        ChoiceKind kind, string icon, string title, string line, string keywords, (T Value, ChoiceOption Option)[] choices, Action<T>? applied = null,
        string? lineWhenOff = null, string? heading = null, string? more = null)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(choices);
        int IndexOf(T value) => Array.FindIndex(choices, choice => EqualityComparer<T>.Default.Equals(choice.Value, value));
        return new ChoiceSettingItem(section, title, () => line, keywords, [.. choices.Select(choice => choice.Option with { Value = choice.Value })], setting.RequiresRestart, kind,
            () => IndexOf(settings.Saved(setting)), () => IndexOf(settings.Get(setting)), async index =>
            {
                var value = choices[index].Value;
                await update.ExecuteAsync(setting, value, CancellationToken.None);
                applied?.Invoke(value);
            }, lineWhenOff, more: more)
        {
            Icon = icon,
            Heading = heading,
        };
    }

    public static ChoiceSettingItem Switch(SettingsSection section, string icon, string title, Func<string> line, string lineWhenOff, string keywords,
        Func<bool> read, Action<bool> change, Func<string?> notice) =>
        new(section, title, line, keywords, [new(Strings.Settings_Off) { Value = false }, new(Strings.Settings_On) { Value = true }],
            requiresRestart: false, ChoiceKind.Switch, () => read() ? 1 : 0, () => read() ? 1 : 0, index => Task.Run(() => change(index == 1)), lineWhenOff, notice)
        {
            Icon = icon,
        };

    public void Refresh()
    {
        _loading = true;
        try
        {
            var saved = _saved();
            Selected = saved >= 0 ? Options[saved] : null;
            var inUse = _inUse();
            Pending = RequiresRestart && saved >= 0 && inUse >= 0 && saved != inUse
                ? Localized.Format(Strings.Settings_RequiresRestartWillBeUsed, Options[saved].Text, Options[inUse].Text)
                : null;
            var off = saved == 0 ? _lineWhenOff : null;
            Line = Pending ?? off ?? _line();
            More = off is null ? _more : null;
            Notice = _notice?.Invoke();
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnSelectedChanged(ChoiceOption? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        var index = Options.ToList().IndexOf(value);
        if (index == _saved())
        {
            Dispatch(Refresh);
            return;
        }

        Saving = SaveAsync(index);
    }

    private async Task SaveAsync(int index)
    {
        Failure = null;
        try
        {
            await _choose(index);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            Failure = Localized.Format(Strings.Settings_CouldNotSave, Options[index].Text, FailureTexts.Of(exception));
        }

        Refresh();
    }

    private static void Dispatch(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
}

public sealed partial class StatusSettingItem(SettingsSection section, string title, string line, string keywords)
    : SettingItem(section, title, line, keywords)
{
    [ObservableProperty]
    public partial StatusKind PillKind { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPill), nameof(Spoken))]
    public partial string? PillText { get; private set; }

    protected override string? Label => PillText;

    [ObservableProperty]
    public partial string? Value { get; set; }

    [ObservableProperty]
    public partial string? Figure { get; set; }

    [ObservableProperty]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial string? ActionText { get; set; }

    public string? ActionName => ActionText is null ? null : Localized.Format(Strings.Settings_ActionNamed, ActionText, Title);

    [ObservableProperty]
    public partial ICommand? Action { get; set; }

    public bool HasPill => PillText is not null;

    public void SetPill(StatusKind kind, string text)
    {
        PillKind = kind;
        PillText = text;
    }
}

public sealed partial class TextSettingItem(SettingsSection section, string title, string line, string keywords, Func<string> text)
    : SettingItem(section, title, line, keywords)
{
    private string? _text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(ToggleAccessibleName), nameof(Text))]
    public partial bool IsExpanded { get; set; }

    public string ToggleText => IsExpanded ? Strings.Settings_HideTheText : Strings.Settings_ShowTheText;

    public string ToggleAccessibleName => Localized.Format(Strings.Settings_ActionNamed, ToggleText, Title);

    public string? Text => IsExpanded ? _text ??= text() : null;

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}
