using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Migration;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Migration;

public sealed partial class SourceChoice(ImportSource source, Action changed) : ObservableObject
{
    public ModManager? Manager => source.Manager;

    public string Name => MigrationTexts.NameOf(source.Manager);

    public string Facts => source.Manager is null
        ? MigrationTexts.Counted(source.Mods, Strings.Migration_OneLooseMod, Strings.Migration_LooseMods)
        : source.Profiles == 0 ? MigrationTexts.Mods(source.Mods)
        : $"{MigrationTexts.Mods(source.Mods)} · {MigrationTexts.Counted(source.Profiles, Strings.Migration_OneProfile, Strings.Migration_Profiles)}";

    public string Size => Formats.Size(source.Bytes);

    public string AccessibleName => $"{Name}. {Facts}. {Size}";

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = true;

    partial void OnIsChosenChanged(bool value) => changed();
}

public sealed record ModLine(string Name, string Source, bool IsActivated, bool IsLoose)
{
    public string State => IsActivated ? Strings.Library_Activated : Strings.Library_Deactivated;

    public string AccessibleName => $"{Name}. {Source}. {State}";
}

public sealed record ProfileLine(string Name, string Count)
{
    public string AccessibleName => $"{Name}. {Count}";
}

public sealed record ImportStep(string Text, string? Figures, double? Progress, bool IsDone, bool IsRunning)
{
    public bool IsWaiting => !IsDone && !IsRunning;

    public bool HasProgress => Progress is not null;

    public double ProgressValue => Progress ?? 0;
}

public sealed record FailedLine(string Name, string Reason);

public sealed class OriginalsNotice(IReadOnlyList<GameModFile> files, OriginalsRemoval? removal)
{
    private readonly RemovedOriginals? _outcome = removal?.Outcome;

    public bool IsRunning => removal is { IsRunning: true };

    public bool IsDone => _outcome is not null;

    public bool CanRemove => !IsRunning && !IsDone;

    public string Title => _outcome is not { } outcome ? Localized.Format(Strings.Migration_OriginalsTitle, Formats.Size(files.Sum(file => file.Size)))
        : outcome.Files == 0 ? Strings.Migration_NoneRemoved
        : Localized.Format(Strings.Migration_RemovedTitle, Formats.Size(outcome.Bytes));

    public string? Text => _outcome is not { } outcome ? Strings.Migration_OriginalsLede : outcome.Files == 0 ? null : Strings.Migration_RemovedLede;

    public string? Problem => removal?.Failure is { } failure ? FailureTexts.Of(failure)
        : _outcome is { Kept.Count: > 0 } outcome ? MigrationTexts.Counted(outcome.Kept.Count, Strings.Migration_OneOriginalKept, Strings.Migration_OriginalsKept)
        : null;

    public string Figures => Localized.Format(Strings.Activity_Of, removal?.Completed ?? 0, files.Count);

    public double Progress => (double)(removal?.Completed ?? 0) / Math.Max(1, files.Count);
}

internal static class MigrationTexts
{
    private const int NamedMods = 3;

    public static string NameOf(ModManager? manager) => manager switch
    {
        ModManager.DeadlockModManager => "Deadlock Mod Manager",
        ModManager.Grimoire => "Grimoire",
        ModManager.Hideout => "Hideout",
        _ => Strings.Migration_OtherMods,
    };

    public static string Counted(int count, string one, string many) => Localized.Format(count == 1 ? one : many, count);

    public static string Mods(int count) => Counted(count, Strings.Library_1Mod, Strings.Library_Mods);

    public static string Names(IReadOnlyList<string> names)
    {
        var named = string.Join(", ", names.Take(NamedMods).Select(OneLine));
        return names.Count <= NamedMods ? named : Localized.Format(Strings.Migration_NamesAndMore, named, names.Count - NamedMods);
    }

    public static string OneLine(string name)
    {
        var plain = string.Concat(name.Select(letter => char.IsControl(letter) || char.IsWhiteSpace(letter) || IsBidiControl(letter) ? ' ' : letter));
        return string.Join(' ', plain.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsBidiControl(char letter) => letter is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C';
}
