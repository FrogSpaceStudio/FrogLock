using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Library;

public sealed record OverlapRow(string Name, string Files, string Winner)
{
    public string AccessibleName => $"{Name}: {Files}. {Winner}";
}

public sealed record OverlapDetails(StatusKind Kind, string Status, string Note, IReadOnlyList<OverlapRow> Rows, string? NotAnalyzed)
{
    public bool HasRows => Rows.Count > 0;

    public bool HasNotAnalyzed => NotAnalyzed is not null;

    internal static OverlapDetails Of(LibraryEntry entry, IReadOnlyList<LibraryEntry> library, Profile? profile, ChosenLayers? layers,
        ActivateEntry? activate, ComputeOverlaps compute, OverlapState overlaps, bool isolationAvailable)
    {
        if (entry.Selection is not { } selection)
        {
            return new OverlapDetails(StatusKind.Unchecked, Strings.Common_OverlapsNotAnalyzed,
                Strings.Library_ThisPackageIsWaitingFor, [], null);
        }

        List<LoadedSet> order = profile is null || layers is null
            ? []
            : [.. ProfileRevision.Freeze([.. layers.EntriesOf(Layer.Global), .. layers.EntriesOf(Layer.Profile)], library)
                .Select(item => new LoadedSet(item.EntryId, item.Set))];
        var chosen = order.Any(item => item.EntryId == entry.Id);
        var goesLast = false;
        if (!chosen)
        {
            var at = order.FindIndex(item => activate?.Before?.Contains(item.EntryId) == true && layers?.Global.Entries.Contains(item.EntryId) == false);
            goesLast = at < 0;
            at = goesLast ? order.Count : at;
            order.InsertRange(at, selection.Sets.Select(set => new LoadedSet(entry.Id, set)));
        }

        var report = compute.Execute(order);
        var names = library.ToDictionary(item => item.Id, item => item.Name);
        if (report.NotAnalyzed.FirstOrDefault(set => set.EntryId == entry.Id) is { } mine)
        {
            return new OverlapDetails(StatusKind.Unchecked, Strings.Library_OverlapsNotAnalyzed,
                OverlapTexts.WhyNotAnalyzed(mine.Problem, overlaps.FailureOf(selection.Sets[0]), isolationAvailable), [], null);
        }

        var rows = report.Of(entry.Id).Select(overlap => new OverlapRow(
            names.GetValueOrDefault(overlap.Other(entry.Id), Strings.Library_AnotherMod),
            OverlapTexts.Files(overlap.Paths),
            overlap.Winner == entry.Id ? Strings.Library_ThisModWinsItComes : Localized.Format(Strings.Library_WinsItComesFirst, names.GetValueOrDefault(overlap.Winner, Strings.Library_TheOtherOne)))).ToList();
        var others = order.Count - 1;
        var pending = report.NotAnalyzed.Select(set => names.GetValueOrDefault(set.EntryId, Strings.Library_AnotherMod)).ToList();
        var (kind, status) = (rows.Count, others, pending.Count) switch
        {
            ( > 0, _, _) => (StatusKind.Prepared, Localized.Format(Strings.Library_SharesFilesWith2, OverlapTexts.Mods(rows.Count))),
            (_, 0, _) => (StatusKind.Applied, Strings.Library_SharesNoFilesNoOther),
            (_, _, 0) => (StatusKind.Applied, others == 1 ? Strings.Library_SharesNoFilesWithThe : Localized.Format(Strings.Library_SharesNoFilesWithTheChosen, others)),
            _ => (StatusKind.Unchecked, Localized.Format(Strings.Library_SharesNoFilesWithWhat, OverlapTexts.Mods(pending.Count))),
        };
        var note = profile is null
            ? Strings.Library_WithoutAnInstallationThereIs
            : !goesLast
                ? Localized.Format(Strings.Library_ComparedWithTheModsChosen, profile.Name, OverlapTexts.Rule)
                : Localized.Format(Strings.Library_NotChosenInItIs, profile.Name, OverlapTexts.Rule);
        return new OverlapDetails(kind, status, note, rows, pending.Count == 0 ? null : Localized.Format(Strings.Library_NotAnalyzed2, string.Join(", ", pending.Select(name => Localized.Format(Strings.Common_Quoted, name)))));
    }
}

internal static class OverlapTexts
{
    public static string Rule => Strings.Library_ByFrogLocksOrderTheOne;

    public static string Mods(int count) => count == 1 ? Strings.Library_1Mod : Localized.Format(Strings.Library_Mods, count);

    public static string Files(int count) => count == 1 ? Strings.Common_1File : Localized.Format(Strings.Common_Files, count);

    public static string WhyNotAnalyzed(ProblemKind? problem, Failure? failure, bool isolationAvailable) =>
        problem is { } kind ? Localized.Format(Strings.Library_FrogLockCouldNotIndexThe, FailureTexts.Problem(kind))
        : failure is not null ? Localized.Format(Strings.Library_TheIndexOfThisVPK, FailureTexts.Of(failure.Cause ?? failure))
        : !isolationAvailable ? Strings.Library_ItsPathsHaveNotBeen
        : Strings.Library_ItsPathsHaveNotBeenIndexed;
}
