using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

internal sealed record SettingPlace(string Code, ConfigSection Tab);

public sealed partial class SettingViewModel : ObservableObject
{
    private readonly Action<string, string> _view;

    internal SettingViewModel(FoundSetting setting, CommandRow? command, EngineRow? engine, Action<string, string> view)
    {
        _view = view;
        (Setting, Command, Engine) = (setting, command, engine);
        Lives = setting.Home switch
        {
            SettingHome.Commands => $"{Strings.Config_SectionCommands} · autoexec.cfg",
            SettingHome.Engine => $"{Strings.Config_SectionEngine} · gameinfo.gi",
            _ => $"{Strings.Config_SectionPresets} · gameinfo.gi",
        };
        Body = setting.Home == SettingHome.Presets ? BodyOf(setting.Code) : null;
        Footer = command is { IsCustom: false } ? Localized.Format(Strings.Config_Footer, AutoexecCatalog.CheckedWith) : engine is not null ? Strings.Config_EngineNote : null;
    }

    public FoundSetting Setting { get; }

    public string Title => Setting.Title ?? Setting.Code;

    public string ShownTitle => Setting.Title ?? ConVarTexts.Breakable(Setting.Code);

    public string? Code => Setting.Title is null ? null : Setting.Code;

    public string? ShownCode => Code is { } code ? ConVarTexts.Breakable(code) : null;

    public string Lives { get; }

    public CommandRow? Command { get; }

    public EngineRow? Engine { get; }

    public string? Body { get; }

    public string? Footer { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSetters), nameof(ShowsYoursWins))]
    public partial IReadOnlyList<SettingSetterRow> Setters { get; private set; } = [];

    public bool HasSetters => Setters.Count > 0;

    public bool ShowsYoursWins => Engine is not null && HasSetters && Setters.All(row => row.IsPreset);

    [ObservableProperty]
    public partial string? OthersText { get; private set; }

    internal void Show(IReadOnlyList<SettingSetter> setters, int presets)
    {
        if (setters.Select(Key).SequenceEqual(Setters.Select(row => Key(row.Setter))))
        {
            foreach (var (row, setter) in Setters.Zip(setters))
            {
                row.Setter = setter;
            }
        }
        else
        {
            Setters = [.. setters.Select(setter => new SettingSetterRow(setter))];
        }

        var setting = setters.Count(setter => setter.Preset is not null);
        OthersText = setting == 0 ? Strings.Config_NoPresetTouchesIt
            : (presets - setting) switch
            {
                <= 0 => null,
                1 => Strings.Config_OtherDoesNot,
                var others => Localized.Format(Strings.Config_OthersDoNot, Formats.Count(others)),
            };

        static (string?, string) Key(SettingSetter setter) => (setter.Preset, setter.Name);
    }

    [RelayCommand]
    private void View(SettingSetterRow row) => _view(Setting.Code, row.Setter.Preset!);

    private static string BodyOf(string code)
    {
        var left = PerformanceCatalog.Configs.SelectMany(config => PerformanceContents.Of(config).NotWritten)
            .First(left => string.Equals(left.Setting.Name, code, StringComparison.OrdinalIgnoreCase));
        return ConVarTexts.Reason(left.Reason, PerformanceCatalog.Find(code)?.IgnoredSince);
    }
}
