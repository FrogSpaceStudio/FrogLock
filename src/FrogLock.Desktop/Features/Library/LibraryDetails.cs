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

public sealed record FindingRow(string Path, string Kind);

public sealed record MemberRow(string Path, string Part, string Size, string Sha256);

public sealed record SetDetails(string Title, IReadOnlyList<MemberRow> Members);

public sealed record EntryDetails(
    Guid EntryId,
    string Name,
    string Origin,
    string Package,
    InspectionReport? Report,
    TrustState Trust,
    StatusKind OutcomeKind,
    string OutcomeText,
    IReadOnlyList<FindingRow> Findings,
    IReadOnlyList<string> NotAnalyzed,
    string DecisionText,
    IReadOnlyList<SetDetails> Sets,
    string? SetsNotice)
{
    public bool CanApprove => Report is { Verdict: InspectionVerdict.Completed } && Trust != TrustState.Approved;

    public bool HasFindings => Findings.Count > 0;

    public bool HasNotAnalyzed => NotAnalyzed.Count > 0;

    public bool HasSetsNotice => SetsNotice is not null;

    public bool IsLocal { get; init; }

    public string? NoVersionReason { get; init; }

    public string Installed { get; init; } = "";

    public string UsedBy { get; init; } = "";

    public IReadOnlyList<string> Revisions { get; init; } = [];

    public bool HasRevisions => Revisions.Count > 0;

    public OverlapDetails? Overlaps { get; init; }
}

public sealed class LibraryDetails(ILibraryStore library, IInspectionStore inspections, IPackageWorker worker, DecideTrust decide,
    IProfileStore profiles, IReceiptStore receipts, ComputeOverlaps overlaps, OverlapState indexing, IsolationState isolation)
{
    private const int ListedRevisions = 20;

    public EntryDetails? Read(Guid entryId, ActivateEntry? activate = null, Sha256? package = null)
    {
        if (library.Find(entryId) is not { } entry || (package is not null && !entry.Packages.Contains(package)))
        {
            return null;
        }

        package ??= entry.Package;
        var current = worker.Inspector;
        var report = inspections.FindReport(package, current);
        var decisions = inspections.DecisionsFor(package);
        var trust = TrustDecision.StateOf(decisions, current);
        var decided = decisions.Where(decision => decision.Inspector == current).MaxBy(decision => decision.DecidedAt);
        var (kind, outcome) = OutcomeOf(report, current);
        return new EntryDetails(
            entry.Id,
            entry.Name,
            entry.Release is { } release ? Provenance(release) : entry.AdoptedFrom is { } adopted ? Localized.Format(Strings.Library_AdoptedFrom, adopted) : entry.Origin,
            package.Hex,
            report,
            trust,
            kind,
            outcome,
            [.. report?.Findings.Select(finding => new FindingRow(string.Join('/', finding.Label), KindOf(finding))) ?? []],
            [.. report?.NotAnalyzed.Select(item => $"{string.Join('/', item.Label)}: {ReasonOf(item.Reason)}") ?? []],
            DecisionOf(trust, decided),
            [.. entry.Sets.Select((set, index) => new SetDetails(
                Localized.Format(Strings.Library_Set, index + 1, (entry.Sets.Count > 1 && entry.Selection?.Sets.Contains(set) == true ? Strings.Library_InUse : ""), set.Members.Count, (set.Members.Count == 1 ? Strings.Common_File : Strings.Common_Files2), Formats.Size(set.Size)),
                [.. set.Members.Select(member => new MemberRow(
                    member.Label.Count == 0 ? Strings.Library_TheFileItself : string.Join('/', member.Label),
                    member.Part,
                    Formats.Size(member.Size),
                    member.Sha256.Hex))]))],
            entry.Selection is null
                ? Localized.Format(Strings.Library_ThisPackageHasVPKSets, entry.Sets.Count)
                : null)
        {
            IsLocal = entry.Release is null,
            NoVersionReason = entry.Release is { Version: null } ? Strings.Library_NoVersionDeclaredByThe : null,
            Installed = entry.Release is { } installed
                ? Localized.Format(Strings.Library_InstalledOnFrom, Formats.LongDate(installed.InstalledAt), installed.Item.Provider, installed.Item.Section, installed.Item.Id)
                : entry.AdoptedFrom is { } from
                ? Localized.Format(Strings.Library_AdoptedOnItIsA, Formats.LongDate(entry.ImportedAt), from)
                : Localized.Format(Strings.Library_ImportedOnFromTheLocal, Formats.LongDate(entry.ImportedAt), Path.GetFileName(entry.Origin)),
            UsedBy = UsedByOf(entry.Id),
            Revisions = RevisionsOf(entry.Id),
            Overlaps = OverlapsOf(entry, activate),
        };
    }

    public string? ReviewReasonOf(Guid entryId) => library.Find(entryId) is { } entry ? ReviewReasonOf(entry.Package) : null;

    public string? ReviewReasonOf(Guid entryId, Sha256 package) =>
        library.Find(entryId) is { } entry && entry.Packages.Contains(package) ? ReviewReasonOf(package) : null;

    private string ReviewReasonOf(Sha256 package)
    {
        if (inspections.FindReport(package, worker.Inspector) is not { } report)
        {
            return Strings.Library_ReasonNoReport;
        }

        var kinds = report.Findings.Where(finding => finding.RequiresReview).Select(finding => finding.Kind).ToHashSet();
        return kinds.Contains(FindingKind.Binary) ? Strings.Library_ReasonProgram
            : kinds.Contains(FindingKind.Script) ? Strings.Library_ReasonScript
            : Strings.Library_ReasonNotDecided;
    }

    public Task DecideAsync(InspectionReport report, TrustVerdict verdict, CancellationToken cancellationToken) =>
        decide.ExecuteAsync(report, verdict, cancellationToken);

    public (OverlapReport Report, ChosenLayers Layers)? ChosenOverlaps()
    {
        if (profiles.Current() is not { } profile)
        {
            return null;
        }

        var layers = new ChosenLayers(profiles.GlobalLayer(), profiles.Draft(profile.Id));
        return (overlaps.Execute([.. ProfileRevision.Freeze([.. layers.EntriesOf(Layer.Global), .. layers.EntriesOf(Layer.Profile)], library.Entries())
            .Select(item => new LoadedSet(item.EntryId, item.Set))]), layers);
    }

    private OverlapDetails OverlapsOf(LibraryEntry entry, ActivateEntry? activate)
    {
        var profile = profiles.Current();
        var layers = profile is null ? null : new ChosenLayers(profiles.GlobalLayer(), profiles.Draft(profile.Id));
        return OverlapDetails.Of(entry, library.Entries(), profile, layers, activate, overlaps, indexing, isolation.IsAvailable);
    }

    private string UsedByOf(Guid entryId)
    {
        var chosen = profiles.Current()?.Id;
        var choosing = profiles.Choosing(entryId);
        return choosing.Count == 0
            ? Strings.Library_NoProfileChoosesIt
            : string.Join(", ", choosing.Select(profile => profile.Id == chosen ? Localized.Format(Strings.Library_Selected, profile.Name) : Localized.Format(Strings.Common_Quoted, profile.Name)));
    }

    private List<string> RevisionsOf(Guid entryId) =>
        [.. profiles.Containing(entryId).Take(ListedRevisions).Select(revision => Localized.Format(Strings.Library_Revision, revision.Profile.Name, revision.Sequence, Formats.Date(revision.SavedAt), Formats.Time(revision.SavedAt), (revision.OperationId is { } operation && receipts.Find(operation) is not null ? Strings.Library_Applied : Strings.Library_Saved)))];

    internal static string Provenance(InstalledRelease release)
    {
        var files = string.Join(", ", release.Files.Select(file => $"{file.Name} ({Formats.Size(file.Size)})"));
        var version = release.Version is { } declared ? Localized.Format(Strings.Library_Version, declared) : Strings.Library_NoDeclaredVersion;
        return Localized.Format(Strings.Library_FileInstalledOn, release.Item.Provider, release.Item.Section, release.Item.Id, version, files, Formats.Date(release.InstalledAt));
    }

    internal static string VersionOf(InspectorVersion version) => Localized.Format(Strings.Library_PolicyAndInspector, version.Policy, version.Inspector);

    private static string VersionOf(InspectionReport report) => report.Reader is { } reader
        ? Localized.Format(Strings.Library_PolicyInspectorAndReader, report.Inspector.Policy, report.Inspector.Inspector, reader)
        : VersionOf(report.Inspector);

    internal static (StatusKind Kind, string Text) OutcomeOf(InspectionReport? report, InspectorVersion current)
    {
        if (report is null)
        {
            return (StatusKind.ReviewRequired,
                Localized.Format(Strings.Library_ThereIsNoReportFrom, VersionOf(current)));
        }

        var stamp = Localized.Format(Strings.Library_WithOn, VersionOf(report), Formats.Date(report.InspectedAt));
        return report.Outcome switch
        {
            InspectionOutcome.NoFindings => (StatusKind.Prepared,
                Localized.Format(Strings.Library_NoFindingsThisIsNot, stamp)),
            InspectionOutcome.ReviewRequired => (StatusKind.ReviewRequired,
                Localized.Format(Strings.Library_ReviewRequiredFindingsFilesThat, stamp, report.Findings.Count(finding => finding.RequiresReview))),
            InspectionOutcome.Incomplete => (StatusKind.Failed,
                Localized.Format(Strings.Library_TheInspectionWasIncompleteA, stamp)),
            _ => (StatusKind.Failed, Localized.Format(Strings.Library_TheInspectionRejectedThePackage, stamp)),
        };
    }

    private static string DecisionOf(TrustState trust, TrustDecision? decided) => trust switch
    {
        TrustState.Approved => Localized.Format(Strings.Library_DecisionApprovedOnYouCan, Formats.Date(decided!.DecidedAt)),
        TrustState.Rejected => Localized.Format(Strings.Library_DecisionKeptBlockedOnIt, Formats.Date(decided!.DecidedAt)),
        TrustState.Expired => Strings.Library_DecisionTheApprovalExpiredBecause,
        _ => Strings.Library_DecisionNoneYetWhileIt,
    };

    private static string KindOf(Finding finding) => finding.Kind switch
    {
        FindingKind.Script => Strings.Library_SystemScript,
        FindingKind.Binary => Strings.Library_ExecutableOrLibrary,
        FindingKind.GameScript => Strings.Library_GameInterfaceScript,
        FindingKind.GameLayout => finding.IsStyle ? Strings.Library_GameInterfaceStyle : Strings.Library_GameInterfaceLayout,
        _ => Strings.Library_OtherFileSetAsideAnd,
    };

    private static string ReasonOf(NotAnalyzedReason reason) => reason switch
    {
        NotAnalyzedReason.UnsupportedArchive => Strings.Library_CompressedInAFormatThis,
        _ => Strings.Library_ChunkThatNoDirectoryVPK,
    };
}
