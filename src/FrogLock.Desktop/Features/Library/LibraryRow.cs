using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryRow : ObservableObject
{
    private bool _updating;

    public LibraryRow(Guid entryId, string name, string size)
    {
        EntryId = entryId;
        Name = name;
        Size = size;
    }

    public LibraryRow(Guid entryId, string name, long bytes)
        : this(entryId, name, Formats.Size(bytes)) => Bytes = bytes;

    public Guid EntryId { get; }

    public string Name { get; }

    public string Size { get; }

    public long Bytes { get; }

    public EntryOrigin Origin { get; init; }

    public bool HasUpdate => UpdateText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(CanChoose), nameof(SwitchText), nameof(ShowsCardStatus))]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    public partial ThumbnailSource? Thumbnail { get; set; }

    [ObservableProperty]
    public partial string? Hero { get; set; }

    public string Initials => Formats.Initials(Name);

    public string SwitchText => IsChosen ? Strings.Library_Activated : Strings.Library_Deactivated;

    public bool ShowsCardStatus => Status is not (StatusKind.Applied or StatusKind.Prepared or StatusKind.Pending);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(ShowsCardStatus))]
    public partial AppliedMark Applied { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(Status), nameof(StatusText), nameof(ShowsCardStatus))]
    public partial DiskObservation Observed { get; private set; } = DiskObservation.Unchecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial DateTimeOffset? CheckedAt { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusText), nameof(ShowsCardStatus))]
    public partial PendingChange? Pending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose), nameof(Status), nameof(ChooseReason), nameof(AccessibleName), nameof(ShowsCardStatus))]
    public partial ChoiceBlock? CannotChoose { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusText), nameof(AccessibleName), nameof(HasUpdate), nameof(ShowsCardStatus))]
    public partial string? UpdateText { get; set; }

    [ObservableProperty]
    public partial Placement? ChosenAt { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Position { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int Total { get; set; }

    public bool CanChoose => CannotChoose is null || IsChosen;

    public string? ChooseReason => CannotChoose is { } block ? ReasonOf(block) : null;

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
        Localized.Format(Strings.Library_Of2, Name, DualMark.Describe(IsChosen, Applied, Observed, CheckedAt), Position, Total, (ChooseReason is { } reason && !IsChosen ? ". " + reason : ""), (UpdateText is { } update ? ". " + update : ""));

    internal void Update(EntryFacts? facts, DateTimeOffset? observedAt)
    {
        _updating = true;
        try
        {
            IsChosen = facts?.Chosen is not null;
            ChosenAt = facts?.Chosen;
            Pending = facts?.Pending;
            CannotChoose = facts?.CannotChoose;
            (Applied, Observed) = facts?.Game switch
            {
                InGame.Applied { Disk: DiskState.Matches } => (AppliedMark.Applied, DiskObservation.Matches),
                InGame.Applied { Disk: DiskState.ChangedOutside } => (AppliedMark.Applied, DiskObservation.ChangedOutside),
                InGame.Applied => (AppliedMark.Applied, DiskObservation.MissingFromGame),
                InGame.NotApplied => (AppliedMark.NotApplied, DiskObservation.Matches),
                _ => (AppliedMark.NotApplied, DiskObservation.Unchecked),
            };
            CheckedAt = Observed == DiskObservation.Unchecked ? null : observedAt;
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
