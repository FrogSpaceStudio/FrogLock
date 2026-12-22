using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Profiles;

public enum NameEdit
{
    None,
    New,
    Duplicate,
    Rename,
}

public sealed partial class ProfilesViewModel : ScreenViewModel
{
    private readonly AppState _state;
    private readonly InstallationState _installations;
    private readonly IProfileStore _profiles;
    private readonly ILibraryStore _library;
    private readonly IReceiptStore _receipts;
    private readonly CreateProfile _create;
    private readonly DuplicateProfile _duplicate;
    private readonly ApplyChosen _apply;
    private readonly RenameProfile _rename;
    private readonly ChooseProfile _choose;
    private readonly DeleteProfile _delete;
    private readonly SaveRevision _save;
    private readonly RevertToRevision _revert;
    private readonly CompareRevisions _compare;
    private readonly Overlays _overlays;
    private CancellationToken _loads;
    private IReadOnlyList<RevisionItem> _draftItems = [];

    public ProfilesViewModel(AppState state, InstallationState installations, IProfileStore profiles, ILibraryStore library, IReceiptStore receipts, CreateProfile create,
        DuplicateProfile duplicate, RenameProfile rename, ChooseProfile choose, DeleteProfile delete, SaveRevision save, RevertToRevision revert,
        CompareRevisions compare, Overlays overlays, ApplyChosen apply)
    {
        _apply = apply;
        _state = state;
        _installations = installations;
        _profiles = profiles;
        _library = library;
        _receipts = receipts;
        _create = create;
        _duplicate = duplicate;
        _rename = rename;
        _choose = choose;
        _delete = delete;
        _save = save;
        _revert = revert;
        _compare = compare;
        _overlays = overlays;
    }

    public ObservableCollection<ProfileRow> Rows { get; } = [];

    public static IReadOnlyList<ProfileOrder> Orders => [new(false, Strings.Profiles_Recent), new(true, Strings.Profiles_Alphabetical)];

    public static IReadOnlyList<ProfileTab> Tabs =>
    [
        new(ProfileTabKind.Content, Strings.Profiles_Content),
        new(ProfileTabKind.History, Strings.Common_History),
        new(ProfileTabKind.Compare, Strings.Profiles_Compare),
        new(ProfileTabKind.Includes, Strings.Profiles_Includes),
    ];

    public static string IncludesText =>
        Strings.Profiles_ThisProfileKeepsModsSelection;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial ProfileOrder Order { get; set; } = Orders[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(Title), nameof(IsChosenSelected), nameof(PrimaryText), nameof(ShowsPrimary), nameof(PrimaryReason),
        nameof(CanPrimary), nameof(CanDelete), nameof(DeleteReason), nameof(Successors))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand), nameof(DuplicateCommand), nameof(StartRenameCommand), nameof(StartDeleteCommand),
        nameof(SaveRevisionCommand))]
    public partial ProfileRow? SelectedRow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContentTab), nameof(IsHistoryTab), nameof(IsCompareTab), nameof(IsIncludesTab))]
    public partial ProfileTab SelectedTab { get; set; } = Tabs[0];

    public bool IsContentTab => SelectedTab.Kind == ProfileTabKind.Content;

    public bool IsHistoryTab => SelectedTab.Kind == ProfileTabKind.History;

    public bool IsCompareTab => SelectedTab.Kind == ProfileTabKind.Compare;

    public bool IsIncludesTab => SelectedTab.Kind == ProfileTabKind.Includes;

    public bool HasSelection => SelectedRow is not null;

    public string Title => SelectedRow?.Name ?? "";

    public bool IsChosenSelected => SelectedRow is not null && SelectedRow.Profile.Id == _state.Snapshot.Chosen?.Id;

    [ObservableProperty]
    public partial string ChoiceLine { get; private set; } = "";

    [ObservableProperty]
    public partial StatusKind ChoiceKind { get; private set; } = StatusKind.Prepared;

    [ObservableProperty]
    public partial string InGameLine { get; private set; } = "";

    [ObservableProperty]
    public partial StatusKind InGameKind { get; private set; } = StatusKind.Prepared;

    [ObservableProperty]
    public partial bool FactsCoincide { get; private set; }

    [ObservableProperty]
    public partial string FactsSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string? ActivationText { get; private set; }

    public string PrimaryText => IsChosenSelected ? Strings.Launch_SolveIt : Localized.Format(Strings.Profiles_Activate, Title);

    public bool ShowsPrimary => !IsChosenSelected || _state.Snapshot is { IsDeploying: false, Plan.Plan.IsEmpty: false };

    public string? PrimaryReason =>
        SelectedRow is null ? Strings.Profiles_ChooseAProfileFromThe
        : _state.Snapshot.Chosen is null ? Strings.Profiles_ChooseTheDeadlockInstallationTo
        : null;

    public bool CanPrimary => PrimaryReason is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingName), nameof(NameAction))]
    public partial NameEdit Editing { get; private set; }

    [ObservableProperty]
    public partial string EditingName { get; set; } = "";

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    public bool IsEditingName => Editing != NameEdit.None;

    public string NameAction => Editing switch
    {
        NameEdit.New => Strings.Profiles_CreateProfile,
        NameEdit.Duplicate => Strings.Profiles_CreateCopy,
        _ => Strings.Profiles_SaveName,
    };

    [ObservableProperty]
    public partial bool IsConfirmingDelete { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDeleteCommand))]
    public partial Profile? Successor { get; set; }

    [ObservableProperty]
    public partial string DeleteText { get; private set; } = "";

    public IReadOnlyList<Profile> Successors => [.. _state.Snapshot.Profiles.Where(profile => profile.Id != SelectedRow?.Profile.Id)];

    public bool NeedsSuccessor => IsChosenSelected;

    public string? DeleteReason => _state.Snapshot.Profiles.Count <= 1 ? Strings.Profiles_ItIsYourOnlyProfile : null;

    public bool CanDelete => SelectedRow is not null && DeleteReason is null;

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial StatusTone NoticeTone { get; private set; } = StatusTone.Info;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContent))]
    public partial IReadOnlyList<ContentRow> Content { get; private set; } = [];

    public bool HasContent => Content.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistory))]
    public partial IReadOnlyList<RevisionRow> History { get; private set; } = [];

    public bool HasHistory => History.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RevertCommand))]
    [NotifyPropertyChangedFor(nameof(RevertText))]
    public partial RevisionRow? SelectedRevision { get; set; }

    public string RevertText => SelectedRevision is { } row
        ? Localized.Format(Strings.Profiles_RevertToRevision, row.Revision.Sequence)
        : Strings.Profiles_RevertToThisRevision;

    [ObservableProperty]
    public partial string RevisionNote { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CompareSide> CompareSides { get; private set; } = [];

    [ObservableProperty]
    public partial CompareSide? CompareBefore { get; set; }

    [ObservableProperty]
    public partial CompareSide? CompareAfter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DiffGroup> Diff { get; private set; } = [];

    [ObservableProperty]
    public partial string DiffSummary { get; private set; } = "";

    internal Task Loading { get; private set; } = Task.CompletedTask;

    public void Reveal(Guid profileId)
    {
        Search = "";
        SelectedRow = Rows.FirstOrDefault(row => row.Profile.Id == profileId) ?? SelectedRow;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _state.PropertyChanged += OnStateChanged;
        Show(_state.Snapshot);
        _state.Refresh();
    }

    protected override void OnDeactivated()
    {
        _state.PropertyChanged -= OnStateChanged;
        CancelEditing();
    }

    [RelayCommand]
    private void New() => StartEditing(NameEdit.New, FreeName(Strings.Profiles_NewProfile2));

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate() => StartEditing(NameEdit.Duplicate, FreeName(Localized.Format(Strings.Profiles_CopyOf, Title)));

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void StartRename() => StartEditing(NameEdit.Rename, Title);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmNameAsync()
    {
        try
        {
            var profile = Editing switch
            {
                NameEdit.New => await _create.ExecuteAsync(EditingName, _loads),
                NameEdit.Duplicate when SelectedRow is { } source => await _duplicate.ExecuteAsync(source.Profile.Id, EditingName, _loads),
                NameEdit.Rename when SelectedRow is { } renamed => await _rename.ExecuteAsync(renamed.Profile.Id, EditingName, _loads),
                _ => null,
            };
            var done = Editing switch
            {
                NameEdit.New => Strings.Profiles_ProfileCreatedEmptyActivateIt,
                NameEdit.Duplicate => Strings.Profiles_CopyCreatedWithTheOriginals,
                _ => Strings.Profiles_NameChangedItsContentAnd,
            };
            CancelEditing();
            await RefreshAsync();
            if (profile is not null)
            {
                Reveal(profile.Id);
            }

            Say(done, StatusTone.Ok);
        }
        catch (ProfileNameException exception)
        {
            NameError = FailureTexts.Of(exception);
        }
        catch (ProfileNotFoundException exception)
        {
            CancelEditing();
            Say(FailureTexts.Of(exception), StatusTone.Warn);
        }
    }

    [RelayCommand]
    private void CancelEditing()
    {
        Editing = NameEdit.None;
        NameError = null;
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task StartDeleteAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        var revisions = await Task.Run(() => _profiles.Revisions(row.Profile.Id).Count, _loads);
        var chosen = IsChosenSelected
            ? Strings.Profiles_ItIsTheSelectedProfile
            : _state.Snapshot.InGame is InGameProfile.Saved { Revision.Profile.Id: var inGame } && inGame == row.Profile.Id
                ? Localized.Format(Strings.Profiles_WhatIsInTheGameBelongs, _state.Snapshot.Chosen?.Name)
                : "";
        DeleteText = Localized.Format(Strings.Profiles_WhatIsChosenInAnd, row.Name, ProfileTexts.Mods(_draftItems.DistinctBy(item => item.EntryId).Count()), revisions, (revisions == 1 ? Strings.Profiles_Revision3 : Strings.Profiles_Revisions), chosen);
        Successor = NeedsSuccessor && Successors is [var first, ..] ? first : null;
        OnPropertyChanged(nameof(Successors));
        OnPropertyChanged(nameof(NeedsSuccessor));
        IsConfirmingDelete = true;
    }

    [RelayCommand(CanExecute = nameof(CanConfirmDelete), AllowConcurrentExecutions = false)]
    private async Task ConfirmDeleteAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        var wasChosen = IsChosenSelected;
        try
        {
            var deleted = await _delete.ExecuteAsync(row.Profile.Id, Successor?.Id, _loads);
            await _apply.RequestAsync();
            IsConfirmingDelete = false;
            await RefreshAsync();
            Reveal(deleted.Chosen.Id);
            Say(wasChosen
                ? Localized.Format(Strings.Profiles_DeletedIsNowTheSelected, deleted.Deleted.Name, deleted.Chosen.Name)
                : Localized.Format(Strings.Profiles_DeletedTheLibraryAndThe, deleted.Deleted.Name), StatusTone.Ok);
        }
        catch (Exception exception) when (exception is ProfileDeletionRefusedException or ProfileNotFoundException)
        {
            IsConfirmingDelete = false;
            Say(FailureTexts.Of(exception), StatusTone.Warn);
            await RefreshAsync();
        }
    }

    private bool CanConfirmDelete() => !NeedsSuccessor || Successor is not null;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand(CanExecute = nameof(CanPrimary), AllowConcurrentExecutions = false)]
    private async Task PrimaryAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        var applying = false;
        if (!IsChosenSelected)
        {
            try
            {
                await _choose.ExecuteAsync(row.Profile.Id, _loads);
                applying = await _apply.RequestAsync();
            }
            catch (ProfileNotFoundException exception)
            {
                Say(FailureTexts.Of(exception), StatusTone.Warn);
                return;
            }

            await RefreshAsync();
        }

        if (!applying)
        {
            _overlays.Open(_installations.NeedsWritePermission ? new WritePermissionRoute() : new PlanReviewRoute());
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = false)]
    private async Task SaveRevisionAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        try
        {
            var revision = await _save.ExecuteAsync(row.Profile.Id, RevisionNote, _loads);
            RevisionNote = "";
            Say(Localized.Format(Strings.Profiles_RevisionSavedWithSavingDoes, revision.Sequence, ProfileTexts.Mods(revision.Items.DistinctBy(item => item.EntryId).Count())), StatusTone.Ok);
            await RefreshAsync();
            await (Loading = LoadDetailsAsync(row));
        }
        catch (ProfileNotFoundException exception)
        {
            Say(FailureTexts.Of(exception), StatusTone.Warn);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRevert), AllowConcurrentExecutions = false)]
    private async Task RevertAsync()
    {
        if (SelectedRow is not { } row || SelectedRevision is not { } source)
        {
            return;
        }

        try
        {
            var restored = await _revert.ExecuteAsync(row.Profile.Id, source.Revision.Id, _loads);
            await _apply.RequestAsync();
            var missing = restored.NotInLibrary switch
            {
                0 => "",
                1 => Strings.Profiles_1ModFromThatRevision,
                var count => Localized.Format(Strings.Profiles_ModsFromThatRevisionAre, count),
            };
            Say(Localized.Format(Strings.Profiles_RevisionCreatedIdenticalToRevision, restored.Revision.Sequence, source.Revision.Sequence, missing),
                StatusTone.Ok);
            await RefreshAsync();
            await (Loading = LoadDetailsAsync(row));
        }
        catch (Exception exception) when (exception is ProfileNotFoundException or ArgumentException)
        {
            Say(FailureTexts.Of(exception), StatusTone.Warn);
        }
    }

    private bool CanRevert() => SelectedRevision is not null;

    partial void OnSearchChanged(string value) => Show(_state.Snapshot);

    partial void OnOrderChanged(ProfileOrder value) => Show(_state.Snapshot);

    partial void OnSelectedRowChanged(ProfileRow? value)
    {
        Notice = null;
        IsConfirmingDelete = false;
        if (Editing is NameEdit.Rename or NameEdit.Duplicate)
        {
            CancelEditing();
        }

        Loading = LoadDetailsAsync(value);
    }

    partial void OnCompareBeforeChanged(CompareSide? value) => Loading = CompareAsync();

    partial void OnCompareAfterChanged(CompareSide? value) => Loading = CompareAsync();

    private void StartEditing(NameEdit mode, string name)
    {
        IsConfirmingDelete = false;
        NameError = null;
        EditingName = name;
        Editing = mode;
    }

    private string FreeName(string stem)
    {
        var taken = _state.Snapshot.Profiles.Select(profile => profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = stem.Length > Profile.MaxNameLength ? stem[..Profile.MaxNameLength].TrimEnd() : stem;
        for (var number = 2; taken.Contains(name); number++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{stem} {number}");
        }

        return name;
    }

    private void Say(string text, StatusTone tone)
    {
        NoticeTone = tone;
        Notice = text;
    }

    private async Task RefreshAsync()
    {
        _state.Refresh();
        await _state.Refreshing;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Show(_state.Snapshot);
        }
    }

    private void Show(AppSnapshot snapshot)
    {
        var selected = SelectedRow?.Profile.Id ?? snapshot.Chosen?.Id;
        IEnumerable<Profile> listed = snapshot.Profiles.Where(profile => Search.Length == 0 || profile.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (Order.Alphabetical)
        {
            listed = listed.OrderBy(profile => profile.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true));
        }

        var rows = listed.Select(profile => ProfileRow.Of(profile, snapshot)).ToList();
        if (!rows.SequenceEqual(Rows))
        {
            Rows.Clear();
            foreach (var row in rows)
            {
                Rows.Add(row);
            }
        }

        var next = Rows.FirstOrDefault(row => row.Profile.Id == selected) ?? (Rows.Count > 0 ? Rows[0] : null);
        if (Equals(next, SelectedRow))
        {
            Loading = LoadDetailsAsync(SelectedRow);
        }
        else
        {
            SelectedRow = next;
        }

        OnPropertyChanged(nameof(IsChosenSelected));
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(ShowsPrimary));
        OnPropertyChanged(nameof(PrimaryReason));
        OnPropertyChanged(nameof(CanPrimary));
        OnPropertyChanged(nameof(DeleteReason));
        OnPropertyChanged(nameof(CanDelete));
        PrimaryCommand.NotifyCanExecuteChanged();
        StartDeleteCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadDetailsAsync(ProfileRow? row)
    {
        if (row is null)
        {
            Content = [];
            History = [];
            CompareSides = [];
            ChoiceLine = "";
            InGameLine = "";
            FactsCoincide = false;
            FactsSummary = "";
            ActivationText = null;
            return;
        }

        var snapshot = _state.Snapshot;
        var (items, revisions, applied) = await Task.Run(() =>
        {
            var entries = _library.Entries();
            var draft = ProfileRevision.Freeze(ProfileLayerOf(row.Profile.Id), entries);
            var stored = _profiles.Revisions(row.Profile.Id);
            var confirmed = stored.Where(revision => revision.OperationId is { } operation && _receipts.Find(operation) is not null)
                .Select(revision => revision.Id).ToHashSet();
            return (draft, stored, confirmed);
        }, _loads);
        if (SelectedRow != row)
        {
            return;
        }

        _draftItems = items;
        var names = snapshot.Entries.ToDictionary(entry => entry.Id, entry => entry.Name);
        Content = [.. items.Select(item => item.EntryId).Distinct().Select((entryId, position) => new ContentRow(
            (position + 1).ToString(CultureInfo.InvariantCulture), names.GetValueOrDefault(entryId) ?? Strings.Profiles_NoLongerInTheLibrary2))];
        var selectedRevision = SelectedRevision?.Revision.Id;
        History = [.. revisions.Reverse().Select(revision => new RevisionRow(
            revision,
            Localized.Format(Strings.Profiles_Revision4, revision.Sequence),
            $"{Formats.Date(revision.SavedAt)} {Formats.Time(revision.SavedAt)}",
            OriginOf(revision, applied),
            ProfileTexts.Mods(revision.Items.DistinctBy(item => item.EntryId).Count())))];
        SelectedRevision = History.FirstOrDefault(revision => revision.Revision.Id == selectedRevision);

        var chosen = row.Profile.Id == snapshot.Chosen?.Id;
        var unapplied = chosen && snapshot.Plan is { Plan.IsEmpty: false };
        ChoiceKind = !chosen ? StatusKind.Prepared : unapplied ? StatusKind.Pending : snapshot.Plan is null ? StatusKind.Unchecked : StatusKind.Applied;
        ChoiceLine = Localized.Format(Strings.Profiles_ChoiceLine, chosen ? Strings.Common_Chosen : Strings.Common_NotChosen, ProfileTexts.Mods(items.Count),
            ChoiceKind switch
            {
                StatusKind.Pending => Localized.Format(Strings.Profiles_UnappliedChanges, snapshot.PendingEntries),
                StatusKind.Applied => Strings.Profiles_AllApplied,
                _ => "",
            });
        InGameKind = snapshot.InGame switch
        {
            InGameProfile.Saved saved when saved.Revision.Profile.Id == row.Profile.Id => StatusKind.Applied,
            InGameProfile.Saved or InGameProfile.Empty or InGameProfile.Unsaved => StatusKind.Prepared,
            _ => StatusKind.Unchecked,
        };
        InGameLine = Localized.Format(Strings.Profiles_InGameLine, ProfileTexts.InGame(snapshot.InGame, row.Profile.Id));
        var own = ChoiceKind == StatusKind.Applied && snapshot.InGame is InGameProfile.Saved inGame && inGame.Revision.Profile.Id == row.Profile.Id
            ? inGame.Revision
            : null;
        FactsSummary = own is null ? "" : Localized.Format(Strings.Profiles_ChosenAndInGame, ProfileTexts.Mods(items.Count), own.Sequence);
        FactsCoincide = own is not null;
        ActivationText = chosen ? null : ProfileTexts.Activation(row.Profile, snapshot.Chosen, snapshot.InGame, items);

        var before = CompareBefore;
        var after = CompareAfter;
        CompareSides = [
            new CompareSide.InGame(),
            new CompareSide.Draft(row.Profile.Id, row.Name),
            .. snapshot.Profiles.Where(profile => profile.Id != row.Profile.Id).Select(profile => new CompareSide.Draft(profile.Id, profile.Name)),
            .. revisions.Reverse().Select(revision => new CompareSide.Revision(row.Profile.Id, revision.Id, row.Name, revision.Sequence)),
        ];
        CompareBefore = CompareSides.FirstOrDefault(side => side == before) ?? CompareSides[0];
        CompareAfter = CompareSides.FirstOrDefault(side => side == after) ?? CompareSides[1];
        await CompareAsync();
    }

    private static string OriginOf(ProfileRevision revision, HashSet<Guid> applied)
    {
        var origin = revision switch
        {
            { RevertedFrom: { } from } => Localized.Format(Strings.Profiles_RevertedToRevision, from),
            { OperationId: not null } when applied.Contains(revision.Id) => Strings.Profiles_Applied,
            { OperationId: not null } => Strings.Profiles_SavedOnApplyTheOperation,
            _ => Strings.Profiles_SavedManually,
        };
        return revision.Note is { } note ? $"{origin} · {note}" : origin;
    }

    private async Task CompareAsync()
    {
        if (CompareBefore is not { } before || CompareAfter is not { } after)
        {
            Diff = [];
            DiffSummary = "";
            return;
        }

        var snapshot = _state.Snapshot;
        var diff = await Task.Run(() => _compare.Execute(ItemsOf(before, snapshot), ItemsOf(after, snapshot)), _loads);
        if (CompareBefore != before || CompareAfter != after)
        {
            return;
        }

        Diff = [.. new[]
            {
                new DiffGroup(Strings.Profiles_Added, [.. diff.Added.Select(DiffRow.Of)]),
                new DiffGroup(Strings.Profiles_Removed, [.. diff.Removed.Select(DiffRow.Of)]),
                new DiffGroup(Strings.Common_Moved, [.. diff.Moved.Select(DiffRow.Of)]),
                new DiffGroup(Strings.Profiles_VariantChanged, [.. diff.VariantChanged.Select(DiffRow.Of)]),
            }.Where(group => group.Lines.Count > 0)];
        DiffSummary = diff.IsEmpty
            ? Localized.Format(Strings.Profiles_AndChooseTheSameMods, before.Text, Inline(after.Text))
            : Localized.Format(Strings.Profiles_FromToAddedRemovedMoved, Inline(before.Text), Inline(after.Text), diff.Added.Count, diff.Removed.Count, diff.Moved.Count, diff.VariantChanged.Count);
    }

    private static string Inline(string side) => char.IsUpper(side[0]) ? char.ToLower(side[0], CultureInfo.CurrentCulture) + side[1..] : side;

    private IReadOnlyList<RevisionItem> ItemsOf(CompareSide side, AppSnapshot snapshot) => side switch
    {
        CompareSide.InGame => snapshot.InGame.Items,
        CompareSide.Draft draft => ProfileRevision.Freeze(ProfileLayerOf(draft.ProfileId), _library.Entries()),
        CompareSide.Revision revision => _profiles.Revisions(revision.ProfileId).FirstOrDefault(found => found.Id == revision.RevisionId)?.Items ?? [],
        _ => [],
    };

    private IReadOnlyList<Guid> ProfileLayerOf(Guid profileId) =>
        new ChosenLayers(_profiles.GlobalLayer(), _profiles.Draft(profileId)).EntriesOf(Layer.Profile);
}
