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
    Game,
    Providers,
    Downloads,
    Startup,
    Appearance,
    Language,
    Accessibility,
    Privacy,
    Security,
    Updates,
    About,
}

public sealed record SectionEntry(SettingsSection Section, string Title, string? Intro = null);

public abstract partial class SettingItem(SettingsSection section, string title, string consequence, string keywords) : ObservableObject
{
    public SettingsSection Section => section;

    public string Title => title;

    public string Consequence => consequence;

    public string Keywords => keywords;

    [ObservableProperty]
    public partial bool IsRevealed { get; set; }

    public bool Matches(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length > 0 && words.All(word =>
            new[] { Title, Consequence, Keywords }.Any(text => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0));
    }
}

public sealed record ChoiceOption(string Text)
{
    public object? Value { get; init; }

    public string? Mark { get; init; }
}

public sealed partial class ChoiceSettingItem : SettingItem
{
    private readonly Func<int> _saved;
    private readonly Func<int> _inUse;
    private readonly Func<int, Task> _choose;
    private readonly Func<string?>? _notice;
    private bool _loading;

    private ChoiceSettingItem(SettingsSection section, string title, string consequence, string keywords, IReadOnlyList<ChoiceOption> options,
        bool requiresRestart, bool isTiled, Func<int> saved, Func<int> inUse, Func<int, Task> choose, Func<string?>? notice = null)
        : base(section, title, consequence, keywords)
    {
        Options = options;
        RequiresRestart = requiresRestart;
        IsTiled = isTiled;
        _saved = saved;
        _inUse = inUse;
        _choose = choose;
        _notice = notice;
        Refresh();
    }

    public IReadOnlyList<ChoiceOption> Options { get; }

    public bool RequiresRestart { get; }

    public bool IsTiled { get; }

    [ObservableProperty]
    public partial ChoiceOption? Selected { get; set; }

    [ObservableProperty]
    public partial string? Pending { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    internal Task Saving { get; private set; } = Task.CompletedTask;

    public static ChoiceSettingItem For<T>(Setting<T> setting, CurrentSettings settings, UpdateSetting update, SettingsSection section,
        string title, string consequence, string keywords, (T Value, ChoiceOption Option)[] choices, Action<T>? applied = null, bool tiled = false)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(choices);
        int IndexOf(T value) => Array.FindIndex(choices, choice => EqualityComparer<T>.Default.Equals(choice.Value, value));
        return new ChoiceSettingItem(section, title, consequence, keywords, [.. choices.Select(choice => choice.Option with { Value = choice.Value })], setting.RequiresRestart, tiled,
            () => IndexOf(settings.Saved(setting)), () => IndexOf(settings.Get(setting)), async index =>
            {
                var value = choices[index].Value;
                await update.ExecuteAsync(setting, value, CancellationToken.None);
                applied?.Invoke(value);
            });
    }

    public static ChoiceSettingItem Switch(SettingsSection section, string title, string consequence, string keywords,
        Func<bool> read, Action<bool> change, Func<string?> notice) =>
        new(section, title, consequence, keywords, [new(Strings.Settings_Off) { Value = false }, new(Strings.Settings_On) { Value = true }],
            requiresRestart: false, isTiled: false, () => read() ? 1 : 0, () => read() ? 1 : 0, index => Task.Run(() => change(index == 1)), notice);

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
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Failure = Localized.Format(Strings.Settings_CouldNotSave, Options[index].Text, FailureTexts.Of(exception));
        }

        Refresh();
    }

    private static void Dispatch(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
}

public sealed partial class StatusSettingItem(SettingsSection section, string title, string consequence, string keywords)
    : SettingItem(section, title, consequence, keywords)
{
    [ObservableProperty]
    public partial StatusKind PillKind { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPill))]
    public partial string? PillText { get; private set; }

    [ObservableProperty]
    public partial string? Value { get; set; }

    [ObservableProperty]
    public partial string? Detail { get; set; }

    [ObservableProperty]
    public partial string? Notice { get; set; }

    [ObservableProperty]
    public partial string? ActionText { get; set; }

    [ObservableProperty]
    public partial ICommand? Action { get; set; }

    public bool HasPill => PillText is not null;

    public void SetPill(StatusKind kind, string text)
    {
        PillKind = kind;
        PillText = text;
    }
}

public sealed partial class TextSettingItem(SettingsSection section, string title, string consequence, string keywords, Func<string> text)
    : SettingItem(section, title, consequence, keywords)
{
    private string? _text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(ToggleAccessibleName), nameof(Text))]
    public partial bool IsExpanded { get; set; }

    public string ToggleText => IsExpanded ? Strings.Settings_HideTheText : Strings.Settings_ShowTheText;

    public string ToggleAccessibleName => $"{ToggleText}: {Title}";

    public string? Text => IsExpanded ? _text ??= text() : null;

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}
