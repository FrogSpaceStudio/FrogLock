using FrogLock.Core.Deployment;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public sealed record PortraitChoice(Guid Hud, string HudName, int Skins, int Images, bool HudOnTop, bool CanChange)
{
    public bool SkinsOnTop { get; init; }

    public bool IsMixed => !HudOnTop && !SkinsOnTop;

    public IReadOnlyList<Guid> Huds { get; init; } = [];

    public LibraryRow? HudRow { get; init; }

    public LibraryRow? SkinRow { get; init; }

    public bool MovesMore { get; init; }

    public Guid? InGlobal { get; init; }

    public string? InGlobalName { get; init; }

    public bool IsHudInGlobal => InGlobal == Hud;

    public string HudNames { get; init; } = "";

    public string Body => (Huds.Count > 1, SkinRow) switch
    {
        (false, { } skin) => Localized.Format(Strings.Library_PortraitsBodyOne, HudName, skin.Name),
        (false, null) => Localized.Format(Strings.Library_PortraitsBody, HudName, Skins),
        (true, { } skin) => Localized.Format(Strings.Library_PortraitsBodyHudsOne, Huds.Count, skin.Name),
        (true, null) => Localized.Format(Strings.Library_PortraitsBodyHuds, Huds.Count, Skins),
    };

    public string HudOption => Huds.Count > 1 ? Strings.Library_PortraitsHuds : Strings.Library_PortraitsHud;

    public string? SkinsNote => MovesMore ? null : Strings.Library_PortraitsSkinsNote;

    public string WholeHudText => Huds.Count > 1 ? Strings.Library_PortraitsWholeHuds : Strings.Library_PortraitsWholeHud;

    internal string HudsChosen => Huds.Count > 1 ? Strings.Library_PortraitsNowHuds : Strings.Library_PortraitsNowHud;

    internal bool Matches(PortraitChoice? other) =>
        other is not null && this with { Huds = other.Huds, HudRow = other.HudRow, SkinRow = other.SkinRow } == other
        && Huds.SequenceEqual(other.Huds) && ReferenceEquals(HudRow, other.HudRow) && ReferenceEquals(SkinRow, other.SkinRow);

    public string CountText => Localized.Format(Strings.Library_PortraitsCount, Images, Skins + Huds.Count);

    public string SkinsFigure => Skins.ToString(System.Globalization.CultureInfo.CurrentCulture);

    public bool HasSkinRow => SkinRow is not null;

    public string? BlockedText => InGlobal is null ? null
        : IsHudInGlobal && Huds.Count == 1 ? Strings.Library_PortraitsGlobal
        : Localized.Format(Strings.Library_GoesFirstInGlobal, InGlobalName);

    public string? MoveToProfileName => InGlobalName is { } name ? Localized.Format(Strings.Library_MoveNamedToProfile, name) : null;
}

public sealed record SharedPair(Guid Shown, string ShownName, Guid Covered, string CoveredName, int Files)
{
    public bool CanSwap { get; init; } = true;

    public bool IsBlocked => !CanSwap;

    public string Text => Files == 1
        ? Localized.Format(Strings.Library_SharedPairOne, ShownName, CoveredName)
        : Localized.Format(Strings.Library_SharedPair, ShownName, CoveredName, Files);

    public string ActionText => Localized.Format(Strings.Library_UseThoseOf, CoveredName);

    public string BlockedText => Localized.Format(Strings.Library_GoesFirstInGlobal, ShownName);

    public string MoveToProfileName => Localized.Format(Strings.Library_MoveNamedToProfile, ShownName);

    internal bool Joins(Guid one, Guid other) => (Shown == one && Covered == other) || (Shown == other && Covered == one);
}

public enum PortraitsLine
{
    HudsShow,

    HudsCover,

    OwnShows,

    SkinsCover,
}

public sealed record OverlapGroups(PortraitChoice? Portraits, IReadOnlyList<SharedPair> Pairs, int Identical)
{
    public bool IsEmpty => Portraits is null && Pairs.Count == 0;

    public int Count => Pairs.Count + (Portraits is null ? 0 : 1);

    public IReadOnlyList<string> NotAnalyzed { get; init; } = [];

    public int Analyzed { get; init; }

    public IReadOnlyDictionary<Guid, PortraitsLine> Lines { get; init; } = new Dictionary<Guid, PortraitsLine>();

    public bool IsFiltered { get; init; }

    public bool HasPortraits => Portraits is not null;

    public bool HasIdentical => Identical > 0;

    public string IdenticalText => Identical == 1 ? Strings.Library_IdenticalNotCountedOne : Localized.Format(Strings.Library_IdenticalNotCounted, Identical);

    public bool HasNotAnalyzed => NotAnalyzed.Count > 0;

    public string? NotAnalyzedText => NotAnalyzed.Count == 0 ? null
        : Localized.Format(Strings.Library_OverlapsUnknown, NotAnalyzed.Count <= 3
            ? string.Join(", ", NotAnalyzed.Select(name => Localized.Format(Strings.Common_Quoted, name)))
            : OverlapTexts.Mods(NotAnalyzed.Count));

    public string? NothingText => !IsEmpty || IsFiltered ? null
        : NotAnalyzed.Count == 0 ? Strings.Library_NothingOverlaps
        : Analyzed > 0 ? Strings.Library_NothingAnalyzedOverlaps
        : null;

    public bool ShowsNothing => NothingText is not null;

    internal bool Matches(OverlapGroups? other) =>
        other is not null && Identical == other.Identical && Analyzed == other.Analyzed && IsFiltered == other.IsFiltered
        && (Portraits is null ? other.Portraits is null : Portraits.Matches(other.Portraits))
        && Pairs.SequenceEqual(other.Pairs) && NotAnalyzed.SequenceEqual(other.NotAnalyzed)
        && Lines.Count == other.Lines.Count && Lines.All(line => other.Lines.TryGetValue(line.Key, out var same) && same == line.Value);

    internal OverlapGroups Where(Func<Guid, bool> found)
    {
        var portraits = Portraits is { } choice && Lines.Keys.Any(found) ? choice : null;
        List<SharedPair> pairs = [.. Pairs.Where(pair => found(pair.Shown) || found(pair.Covered))];
        return ReferenceEquals(portraits, Portraits) && pairs.Count == Pairs.Count ? this : this with { Portraits = portraits, Pairs = pairs, IsFiltered = true };
    }

    internal static OverlapGroups Of(OverlapReport report, IReadOnlyDictionary<Guid, LibraryRow> rows, ChosenLayers layers)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(layers);
        var placements = layers.Placements();
        bool IsHud(Guid id) => rows.GetValueOrDefault(id)?.IsHud == true;
        string Name(Guid id) => rows.GetValueOrDefault(id)?.Name ?? Strings.Library_AnotherMod;
        (int, int) Rank(Guid id) => placements.TryGetValue(id, out var at) ? ((int)at.Layer, at.Position) : (int.MaxValue, 0);
        bool InProfile(Guid id) => placements.TryGetValue(id, out var at) && at.Layer == Layer.Profile;

        var questions = new List<List<Guid>>();
        foreach (var copies in report.PortraitHolders)
        {
            var hudCopies = copies.Where(copy => IsHud(copy.EntryId)).ToList();
            List<Guid> holders = [.. copies
                .Where(copy => IsHud(copy.EntryId) || hudCopies.Any(hud => (hud.Crc32, hud.Size) != (copy.Crc32, copy.Size)))
                .Select(copy => copy.EntryId)];
            if (hudCopies.Count > 0 && holders.Count > hudCopies.Count)
            {
                questions.Add(holders);
            }
        }

        PortraitChoice? portraits = null;
        var lines = new Dictionary<Guid, PortraitsLine>();
        if (questions.Count > 0)
        {
            List<Guid> huds = [.. questions.SelectMany(holders => holders).Where(IsHud).Distinct().OrderBy(Rank)];
            List<Guid> skins = [.. questions.SelectMany(holders => holders).Where(id => !IsHud(id)).Distinct().OrderBy(Rank)];
            var hudFirst = questions.Count(holders => IsHud(holders[0]));
            var inGlobal = huds.Concat(skins).Where(id => !InProfile(id)).OrderBy(Rank).Cast<Guid?>().FirstOrDefault();
            portraits = new PortraitChoice(huds[0], Name(huds[0]), skins.Count, questions.Sum(holders => holders.Count(id => !IsHud(id))),
                hudFirst == questions.Count, inGlobal is null)
            {
                SkinsOnTop = hudFirst == 0,
                Huds = huds,
                HudNames = string.Join(", ", huds.Select(Name)),
                HudRow = rows.GetValueOrDefault(huds[0]),
                SkinRow = skins.Count == 1 ? rows.GetValueOrDefault(skins[0]) : null,
                MovesMore = report.Overlaps.Any(pair => huds.Contains(pair.Winner) != huds.Contains(pair.Loser)
                    && pair.Paths > (skins.Contains(pair.Winner) || skins.Contains(pair.Loser) ? pair.HeroPortraits : 0)),
                InGlobal = inGlobal,
                InGlobalName = inGlobal is { } blocker ? Name(blocker) : null,
            };
            foreach (var id in huds.Concat(skins))
            {
                var mine = questions.Where(holders => holders.Contains(id)).ToList();
                PortraitsLine? line = IsHud(id)
                    ? mine.All(holders => holders[0] == id) ? PortraitsLine.HudsShow : mine.All(holders => !IsHud(holders[0])) ? PortraitsLine.SkinsCover : null
                    : mine.All(holders => IsHud(holders[0])) ? PortraitsLine.HudsCover : mine.All(holders => holders[0] == id) ? PortraitsLine.OwnShows : null;
                if (line is { } known)
                {
                    lines[id] = known;
                }
            }
        }

        var pairs = new List<SharedPair>();
        foreach (var overlap in report.Overlaps)
        {
            var files = IsHud(overlap.Winner) != IsHud(overlap.Loser) ? overlap.Paths - overlap.HeroPortraits : overlap.Paths;
            if (files <= 0)
            {
                continue;
            }

            pairs.Add(new SharedPair(overlap.Winner, Name(overlap.Winner), overlap.Loser, Name(overlap.Loser), files)
            {
                CanSwap = placements.TryGetValue(overlap.Winner, out var shown) && placements.TryGetValue(overlap.Loser, out var covered) && shown.Layer == covered.Layer,
            });
        }

        var byName = StringComparer.CurrentCultureIgnoreCase;
        return new OverlapGroups(portraits, [.. pairs
            .OrderBy(pair => byName.Compare(pair.ShownName, pair.CoveredName) <= 0 ? pair.ShownName : pair.CoveredName, byName)
            .ThenBy(pair => byName.Compare(pair.ShownName, pair.CoveredName) <= 0 ? pair.CoveredName : pair.ShownName, byName)], report.IdenticalPaths)
        {
            NotAnalyzed = [.. report.NotAnalyzed.DistinctBy(set => set.EntryId).Select(set => Name(set.EntryId))],
            Analyzed = report.Analyzed,
            Lines = lines,
        };
    }
}
