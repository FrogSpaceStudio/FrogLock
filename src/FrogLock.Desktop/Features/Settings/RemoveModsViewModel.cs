using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Migration;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Migration;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed record RemoveModsRoute(ModsToRemove What, DownloadedMods Seen, OthersBlock Blocked, Func<Task> Remove) : Route;

public sealed record RemovalLine(string Origin, string Amount, string Fate);

public sealed partial class RemoveModsViewModel(RemoveModsRoute route, Overlays overlays) : ScreenViewModel
{
    private readonly ModsToRemove _what = route.What;

    public string Title { get; } = route.What.Count switch
    {
        0 => Strings.Settings_RemoveLeftoversTitle,
        1 => Localized.Format(Strings.Settings_RemoveModTitle, NameOfOnly(route.What)),
        var count => Localized.Format(Strings.Settings_RemoveModsTitle, Formats.Count(count)),
    };

    public string ConfirmText { get; } = route.What.Count switch
    {
        0 => Strings.Settings_Remove,
        1 => Localized.Format(Strings.Profiles_DeleteNamed, NameOfOnly(route.What)),
        var count => Localized.Format(Strings.Settings_RemoveMods, Formats.Count(count)),
    };

    public IReadOnlyList<RemovalLine> Lines { get; } = [.. LinesOf(route)];

    public IReadOnlyList<string> Notes { get; } = [.. NotesOf(route)];

    public bool HasNotes => Notes.Count > 0;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        overlays.Close();
        await route.Remove();
    }

    [RelayCommand]
    private void Cancel() => overlays.Close();

    private static string NameOfOnly(ModsToRemove what) => what.Own.Count > 0 ? what.Own[0].Entry.Name : what.Others[0].Name;

    private static IEnumerable<RemovalLine> LinesOf(RemoveModsRoute route)
    {
        var what = route.What;
        if (what.Own.Count > 0 || what.Leftovers)
        {
            var bytes = what.Leftovers ? route.Seen.Own.Bytes : what.Own.Sum(mod => mod.Size);
            if (bytes > 0 || what.Own.Count > 0)
            {
                yield return new RemovalLine("FrogLock", Amount(what.Own.Count, bytes), OwnFate(route));
            }
        }

        foreach (var origin in what.Others.GroupBy(mod => mod.Manager))
        {
            yield return new RemovalLine(DownloadedModsViewModel.MigrationNameOf(origin.Key), Amount(origin.Count(), origin.Sum(mod => mod.Size)),
                origin.Key is null ? Strings.Settings_RemoveLooseFate : Localized.Format(Strings.Settings_RemoveManagerFate, MigrationTexts.NameOf(origin.Key)));
        }
    }

    private static string OwnFate(RemoveModsRoute route) => (route.What.Own.Any(mod => mod.InGame), route.Blocked) switch
    {
        _ when route.What.Own.Count == 0 => Strings.Settings_RemoveLeftoversFate,
        (true, OthersBlock.GameNotClosed) => Strings.Settings_RemoveOwnGameOpen,
        (true, OthersBlock.NotAllowed) => Strings.Settings_RemoveOwnNotAllowed,
        _ => Strings.Settings_RemoveOwnFate,
    };

    private static string Amount(int count, long bytes) =>
        count == 0 ? Localized.Format(Strings.Settings_Leftovers, Formats.Size(bytes)) : $"{MigrationTexts.Mods(count)} · {Formats.Size(bytes)}";

    private static IEnumerable<string> NotesOf(RemoveModsRoute route)
    {
        var what = route.What;
        if (what.Own.Count(mod => mod.Entry.Release is null) is > 0 and var local)
        {
            yield return MigrationTexts.Counted(local, Strings.Settings_RemoveLocalOne, Strings.Settings_RemoveLocal);
        }

        foreach (var manager in what.Others.SelectMany(mod => mod.SharedWith).Distinct())
        {
            yield return Localized.Format(Strings.Settings_RemoveShared, MigrationTexts.NameOf(manager));
        }

        if (what.Own.Count > 0 && what.Own.Count == route.Seen.Own.Mods.Count)
        {
            foreach (var manager in (route.Seen.Others?.Mods ?? []).Except(what.Others).Where(mod => mod.WasUnmounted).Select(mod => mod.Manager).OfType<ModManager>().Distinct())
            {
                yield return Localized.Format(Strings.Settings_RemovePlayAgain, MigrationTexts.NameOf(manager));
            }
        }

        foreach (var manager in what.Others.Select(mod => mod.Manager).OfType<ModManager>().Distinct())
        {
            yield return Localized.Format(Strings.Settings_RemoveCloseManager, MigrationTexts.NameOf(manager));
        }
    }
}
