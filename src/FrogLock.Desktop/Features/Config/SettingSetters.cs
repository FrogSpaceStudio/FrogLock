using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public sealed record SettingSetter(string? Preset, string Name, string Value, bool IsInUse, string What)
{
    internal static IReadOnlyList<SettingSetter> Of(string code, IEnumerable<CommunityConfigRow> presets, ConVarsReading? reading)
    {
        var line = reading?.LineOf(code);
        List<SettingSetter> setters = [];
        foreach (var preset in presets.Where(preset => preset.Id is not null))
        {
            var isInUse = reading?.Config?.Id == preset.Id;
            var stored = isInUse ? reading!.Config!.Values.FirstOrDefault(value => IsCode(value.Name)) : null;
            if ((stored?.Value ?? preset.Config?.Values.FirstOrDefault(value => IsCode(value.Name))?.Value) is { } value)
            {
                setters.Add(new SettingSetter(preset.Id, preset.Name, Shown(value), isInUse,
                    stored is null ? Unused(preset.Config!, value) : InUse(stored.IsOn, value)));
            }
        }

        if (line is not null)
        {
            var name = line.Owner != ConVarsOwner.File ? PerformanceViewModel.NameOf(line.Owner)
                : PerformanceCatalog.Find(code) is { Stock: not null } && reading!.GameVersion == PerformanceCatalog.GameVersion ? Localized.Format(Strings.Config_ByHandIn, "gameinfo.gi") : "gameinfo.gi";
            setters.Add(new SettingSetter(null, name, Shown(line.Value ?? "{ }"), IsInUse: false,
                IsCode(FieldOfView.Name) && reading!.CanReplaceByHand ? Strings.Config_LineStaysUntilChanged : Strings.Config_LineStays));
        }

        return setters;

        bool IsCode(string name) => string.Equals(name, code, StringComparison.OrdinalIgnoreCase);

        string Shown(string value) => EngineSettings.Find(code) is { } setting ? EngineTexts.Value(setting, value) : ConVarTexts.Value(PerformanceCatalog.Find(code)?.Kind ?? ConVarKind.Unknown, value);

        string InUse(bool isOn, string value)
        {
            var own = reading!.OwnOf(code) is { IsOn: true } chosen ? chosen : null;
            return own is null && !isOn ? Strings.Config_OffInPreset
                : line is not null ? ConVarTexts.ByHand(line, value, reading.GameVersion)
                : own is not null ? Localized.Format(Strings.Config_YoursStays, EngineTexts.Value(EngineSettings.Find(code)!, own.Value))
                : reading.IsWritten(code, value) ? Strings.Config_SetsItNow
                : reading.Rejection is null && (reading.Block != ConVarsBlockState.Pending || reading.OtherManagers.Count > 0) ? Strings.Config_ChosenNotInFile
                : Strings.Config_SetsItWhenSaved;
        }

        string Unused(PerformanceConfig config, string value)
        {
            var contents = PerformanceContents.Of(config);
            return contents.NotWritten.FirstOrDefault(left => IsCode(left.Setting.Name)) is { } left ? ConVarTexts.Reason(left.Reason, PerformanceCatalog.Find(code)?.IgnoredSince)
                : contents.Written.Any(written => IsCode(written.Name))
                    ? line is not null ? ConVarTexts.ByHand(line, value, reading!.GameVersion) : Strings.Config_SetsItWhenApplied
                : Strings.Config_ComesOff;
        }
    }
}

public sealed partial class SettingSetterRow(SettingSetter setter) : ObservableObject
{
    [ObservableProperty]
    public partial SettingSetter Setter { get; set; } = setter;

    public bool IsPreset => Setter.Preset is not null;

    public string ViewName => $"{Setter.Name}. {Strings.Config_View}";
}
