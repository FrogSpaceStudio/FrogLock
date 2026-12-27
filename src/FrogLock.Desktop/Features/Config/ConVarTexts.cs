using System.Globalization;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Config;

public static class ConVarTexts
{
    public static string Step(int level) => level switch
    {
        <= 1 => Strings.Config_StepLight,
        2 or 3 => Strings.Config_StepBalanced,
        4 => Strings.Config_StepStrong,
        _ => Strings.Config_StepMaximum,
    };

    public static string Category(ConVarCategory category) => category switch
    {
        ConVarCategory.Shadows => Strings.Config_CategoryShadows,
        ConVarCategory.Lighting => Strings.Config_CategoryLighting,
        ConVarCategory.Effects => Strings.Config_CategoryEffects,
        ConVarCategory.Textures => Strings.Config_CategoryTextures,
        ConVarCategory.World => Strings.Config_CategoryWorld,
        ConVarCategory.Characters => Strings.Config_CategoryCharacters,
        ConVarCategory.Interface => Strings.Config_GroupInterface,
        ConVarCategory.Sound => Strings.Config_GroupSound,
        ConVarCategory.Network => Strings.Config_GroupNetwork,
        ConVarCategory.Processor => Strings.Config_CategoryProcessor,
        ConVarCategory.Camera => Strings.Config_CameraTitle,
        _ => Strings.Config_CategoryOther,
    };

    public static string ChangedByYou(int count) => count == 1 ? Strings.Config_OneChangedByYou : Localized.Format(Strings.Config_ChangedByYou, Formats.Count(count));

    public static string Reason(NotWrittenReason reason, int? ignoredSince) => reason switch
    {
        NotWrittenReason.Ignored => ignoredSince is { } version ? Localized.Format(Strings.Config_IgnoredSince, version) : Strings.Config_Ignored,
        NotWrittenReason.Gone => Strings.Config_Gone,
        NotWrittenReason.Development => Strings.Config_Development,
        _ => Strings.Config_DarkensTheMap,
    };

    public static string Value(ConVarKind kind, string value) => kind switch
    {
        ConVarKind.Switch when value is "1" or "true" => Strings.Config_Yes,
        ConVarKind.Switch when value is "0" or "false" => Strings.Config_No,
        ConVarKind.Number when decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) =>
            AutoexecTexts.Number(number),
        _ => value,
    };

    public static string ByHand(ConVarEntry entry, string value, int? gameVersion)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return PerformanceCatalog.Find(entry.Name)?.IsSame(entry.Value, value) == true ? Strings.Config_ByHandSame
            : Localized.Format(gameVersion == PerformanceCatalog.GameVersion ? Strings.Config_ByHandKeeps : Strings.Config_ByHandOther, entry.Value ?? "{ }");
    }

    public static string Breakable(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Replace("_", "_\u200B", StringComparison.Ordinal);
    }
}
