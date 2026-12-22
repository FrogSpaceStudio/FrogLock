using FrogLock.Core.Library.Overlaps;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public sealed record ModConflict(string? CoveredBy, int Covers, string? CoversName)
{
    public PortraitsLine? Portraits { get; init; }

    public string Text => Portraits is PortraitsLine.HudsShow or PortraitsLine.OwnShows && CoveredBy is { } other
        ? PortraitsText + " · " + Localized.Format(Strings.Library_CoveredBy, other)
        : PortraitsText;

    private string PortraitsText => Portraits switch
    {
        PortraitsLine.HudsShow or PortraitsLine.HudsCover => Strings.Library_PortraitsFromHud,
        PortraitsLine.OwnShows => Strings.Library_PortraitsFromSkin,
        PortraitsLine.SkinsCover => Strings.Library_PortraitsFromSkins,
        _ => CoveredBy is { } winner ? Localized.Format(Strings.Library_CoveredBy, winner)
            : CoversName is { } one ? Localized.Format(Strings.Library_ShownOver, one)
            : Localized.Format(Strings.Library_ShownOverMods, Covers),
    };

    public bool IsCovered => Portraits is PortraitsLine.HudsCover or PortraitsLine.SkinsCover || CoveredBy is not null;

    internal static Dictionary<Guid, ModConflict> Of(OverlapReport report, IReadOnlyDictionary<Guid, string> names)
    {
        ArgumentNullException.ThrowIfNull(report);
        string Name(Guid id) => names.GetValueOrDefault(id, Strings.Library_AnotherMod);
        var found = new Dictionary<Guid, ModConflict>();
        foreach (var entry in report.Involved)
        {
            var pairs = report.Of(entry);
            var winner = pairs.FirstOrDefault(pair => pair.Loser == entry)?.Winner;
            var covered = pairs.Where(pair => pair.Winner == entry).Select(pair => pair.Loser).Distinct().ToList();
            found[entry] = new ModConflict(winner is { } id ? Name(id) : null, covered.Count, covered.Count == 1 ? Name(covered[0]) : null);
        }

        return found;
    }

    internal static Dictionary<Guid, ModConflict> Of(OverlapReport report, IReadOnlyDictionary<Guid, string> names, OverlapGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var found = Of(report, names);
        foreach (var (entry, line) in groups.Lines)
        {
            found[entry] = (found.GetValueOrDefault(entry) ?? new ModConflict(null, 0, null)) with { Portraits = line };
        }

        return found;
    }
}
