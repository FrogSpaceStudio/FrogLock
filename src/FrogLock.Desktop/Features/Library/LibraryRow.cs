using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Deployment;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public enum UpdateStage
{
    None,
    Available,
    Queued,
    Downloading,
    Checking,
    Done,
    NeedsChoice,
    NeedsReview,
}

public sealed partial class LibraryRow : ObservableObject
{
    internal const string LocalKind = "local";

    private bool _updating;

    public LibraryRow(Guid entryId, string name)
    {
        EntryId = entryId;
        Name = name;
    }

    public Guid EntryId { get; }

    public string Name { get; }

    public string Size => Formats.Size(Bytes);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Size))]
    public partial long Bytes { get; set; }

    public EntryOrigin Origin { get; init; }

    public bool IsSound { get; init; }

    public bool HasUpdate => UpdateText is not null || Stage is UpdateStage.NeedsChoice or UpdateStage.NeedsReview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(CanChoose), nameof(SwitchText), nameof(ShowsCardStatus), nameof(ShowsTag))]
    [NotifyPropertyChangedFor(nameof(ShowsSwitch), nameof(ShowsReview), nameof(ShowsPick), nameof(SwitchReason))]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    public partial ThumbnailSource? Thumbnail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag), nameof(HasTag), nameof(ShowsTag))]
    public partial string? Hero { get; set; }

    [ObservableProperty]
    public partial Uri? HeroIcon { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag), nameof(HasTag), nameof(ShowsTag), nameof(KindKey))]
    public partial CatalogKind? Kind { get; set; }

    public bool IsHud => Kind == CatalogKind.Hud;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ByLine))]
    public partial string? Author { get; set; }

    [ObservableProperty]
    public partial CatalogItem? Published { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflict), nameof(ConflictText), nameof(IsCovered), nameof(IsOnTop), nameof(AccessibleName))]
    public partial ModConflict? Conflict { get; set; }

    public bool HasConflict => Conflict is not null;

    public bool IsCovered => Conflict is { IsCovered: true };

    public bool IsOnTop => Conflict is { IsCovered: false };

    public string? ConflictText => Conflict?.Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadNumberText))]
    public partial int? LoadNumber { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadNumberText))]
    public partial int? ShownNumber { get; set; }

    public string LoadNumberText => (ShownNumber ?? LoadNumber)?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "";

    [ObservableProperty]
    public partial bool StartsDeactivated { get; set; }

    [ObservableProperty]
    public partial bool CanGoUp { get; set; }

    [ObservableProperty]
    public partial bool CanGoDown { get; set; }

    [ObservableProperty]
    public partial bool CanReorder { get; set; }

    [ObservableProperty]
    public partial bool IsDragged { get; set; }

    public bool IsInGlobal => ChosenAt?.Layer == Layer.Global;

    public string? Tag => Hero ?? (Kind is { } kind ? CatalogCard.KindText(kind) : Origin == EntryOrigin.Local ? Strings.Library_LocalFile : null);

    public bool HasTag => Tag is not null;

    public string? KindKey => Origin == EntryOrigin.Local ? LocalKind : Kind?.ToString();

    public string? ByLine => Author is { } author ? Localized.Format(Strings.Common_ByAuthor, author)
        : Origin == EntryOrigin.Local ? Strings.Library_FromYourComputer
        : null;

    public string Initials => Formats.Initials(Name);

    public bool ShowsCardStatus => Status is StatusKind.MissingFromGame or StatusKind.ChangedOutside;

    public string SwitchText => IsChosen ? Strings.Library_Activated : Strings.Library_Deactivated;

    public bool ShowsTag => HasTag && !ShowsCardStatus;

    public bool ShowsSwitch => !ShowsReview && !ShowsPick;

    public bool ShowsReview => CannotChoose == ChoiceBlock.ReviewRequired;

    public bool NeedsApproval => CannotChoose == ChoiceBlock.ReviewRequired;

    public bool ShowsPick => !IsChosen && CannotChoose == ChoiceBlock.WaitingForSelection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewText))]
    public partial string? ReviewReason { get; set; }

    public string ReviewText => ReviewReason is { } reason ? Localized.Format(Strings.Library_ReviewBecause, reason) : Strings.Common_Review;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(ShowsCardStatus), nameof(ShowsTag))]
    public partial AppliedMark Applied { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(ShowsCardStatus), nameof(ShowsTag))]
    public partial DiskObservation Observed { get; private set; } = DiskObservation.Unchecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial DateTimeOffset? CheckedAt { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusText), nameof(ShowsCardStatus), nameof(ShowsTag))]
    public partial PendingChange? Pending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose), nameof(Status), nameof(ChooseReason), nameof(AccessibleName), nameof(ShowsCardStatus), nameof(ShowsTag))]
    [NotifyPropertyChangedFor(nameof(ShowsSwitch), nameof(ShowsReview), nameof(ShowsPick), nameof(NeedsApproval), nameof(SwitchReason))]
    public partial ChoiceBlock? CannotChoose { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusText), nameof(AccessibleName), nameof(HasUpdate), nameof(ShowsCardStatus), nameof(ShowsTag))]
    public partial string? UpdateText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(ShowsUpdateButton), nameof(ShowsUpdatePlate), nameof(UpdatePlateText), nameof(ShowsUpdateDecision))]
    [NotifyPropertyChangedFor(nameof(UpdateDecisionText), nameof(IsDownloading), nameof(AccessibleName))]
    public partial UpdateStage Stage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatePlateText))]
    public partial double UpdateFraction { get; set; }

    public bool ShowsUpdateButton => Stage == UpdateStage.Available;

    public bool ShowsUpdatePlate => Stage is UpdateStage.Queued or UpdateStage.Downloading or UpdateStage.Checking or UpdateStage.Done;

    public string? UpdatePlateText => Stage switch
    {
        UpdateStage.Queued => Strings.Activity_Queued,
        UpdateStage.Downloading => Localized.Format(Strings.Library_UpdatePercent, (int)Math.Floor(Math.Clamp(UpdateFraction, 0, 1) * 100)),
        UpdateStage.Checking => Strings.Library_Checking,
        UpdateStage.Done => Strings.Library_Updated,
        _ => null,
    };

    public bool IsDownloading => Stage == UpdateStage.Downloading;

    public bool ShowsUpdateDecision => Stage is UpdateStage.NeedsChoice or UpdateStage.NeedsReview;

    public string? UpdateDecisionText => Stage switch
    {
        UpdateStage.NeedsChoice => Strings.Library_ChooseFile,
        UpdateStage.NeedsReview => Strings.Common_Review,
        _ => null,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInGlobal), nameof(AccessibleName))]
    public partial Placement? ChosenAt { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Position { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Total { get; set; }

    public bool CanChoose => CannotChoose is null || IsChosen;

    public string? ChooseReason => CannotChoose is { } block ? ReasonOf(block) : null;

    public string? SwitchReason => NeedsApproval || ShowsPick ? null : ChooseReason;

    public event Action<LibraryRow, bool>? ChosenToggled;

    public StatusKind Status => Observed switch
    {
        DiskObservation.MissingFromGame => StatusKind.MissingFromGame,
        DiskObservation.ChangedOutside => StatusKind.ChangedOutside,
        _ when DualMark.Diverges(IsChosen, Applied) || (IsChosen && Pending == PendingChange.Move) => StatusKind.Pending,
        _ when UpdateText is not null => StatusKind.UpdateAvailable,
        _ => Applied switch
        {
            AppliedMark.Applied => StatusKind.Applied,
            AppliedMark.Unmounted => StatusKind.Unmounted,
            _ => CannotChoose switch
            {
                ChoiceBlock.ReviewRequired => StatusKind.ReviewRequired,
                ChoiceBlock.WaitingForSelection => StatusKind.AwaitingSelection,
                _ => StatusKind.Prepared,
            },
        },
    };

    public string? StatusText => Status == StatusKind.UpdateAvailable ? UpdateText
        : Status != StatusKind.Pending ? null
        : !IsChosen ? Strings.Library_PendRemove
        : Applied == AppliedMark.Applied ? Strings.Common_PendMove
        : Strings.Common_PendAdd;

    public string AccessibleName =>
        Localized.Format(Strings.Library_Of2, Name, DualMark.Describe(IsChosen, Applied, Observed, CheckedAt), Position, Total, (ChooseReason is { } reason && !IsChosen ? ". " + reason : ""), (UpdateText is { } update ? ". " + update : UpdatePlateText is { } plate ? ". " + plate : ""))
        + (IsInGlobal ? ". " + Strings.Common_Global : "")
        + (ConflictText is { } conflict ? ". " + conflict : "");

    internal void Update(EntryFacts? facts, DateTimeOffset? observedAt, bool writing = false, bool? asked = null)
    {
        _updating = true;
        try
        {
            IsChosen = asked ?? (facts?.Chosen is not null);
            ChosenAt = facts?.Chosen;
            Pending = facts?.Pending;
            CannotChoose = facts?.CannotChoose;
            (Applied, var observed) = facts?.Game switch
            {
                InGame.Applied { Disk: DiskState.Matches } => (AppliedMark.Applied, DiskObservation.Matches),
                InGame.Applied { Disk: DiskState.ChangedOutside } => (AppliedMark.Applied, DiskObservation.ChangedOutside),
                InGame.Applied => (AppliedMark.Applied, DiskObservation.MissingFromGame),
                InGame.NotApplied => (AppliedMark.NotApplied, DiskObservation.Matches),
                _ => (AppliedMark.NotApplied, DiskObservation.Unchecked),
            };
            if (!writing || observed is not (DiskObservation.ChangedOutside or DiskObservation.MissingFromGame))
            {
                Observed = observed;
                CheckedAt = observed == DiskObservation.Unchecked ? null : observedAt;
            }
        }
        finally
        {
            _updating = false;
        }
    }

    internal void Revert(bool chosen)
    {
        _updating = true;
        IsChosen = chosen;
        _updating = false;
    }

    internal static string ReasonOf(ChoiceBlock block) => block switch
    {
        ChoiceBlock.NoInstallation => Strings.Library_WithoutAnInstallationTheLibrary,
        ChoiceBlock.WaitingForSelection =>
            Strings.Library_AwaitingSelectionThisPackageHas,
        ChoiceBlock.ReviewRequired => Strings.Library_ReviewRequiredCheckTheInspection,
        _ => Strings.Library_ThisEntryIsNoLonger,
    };

    partial void OnIsChosenChanged(bool value)
    {
        if (!_updating)
        {
            ChosenToggled?.Invoke(this, value);
        }
    }
}
