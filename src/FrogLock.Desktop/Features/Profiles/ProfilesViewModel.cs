using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Deployment;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Features.Stats;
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

public sealed partial class ProfilesViewModel(AppState state, InstallationState installations, IProfileStore profiles, CreateProfile create,
    DuplicateProfile duplicate, RenameProfile rename, ChooseProfile choose, DeleteProfile delete, EditDraft edit, ReadLoadRanks ranks, LibraryImages images,
    INavigator navigator, Overlays overlays, ApplyChosen apply) : ScreenViewModel
{
    private const int CoverCount = 3;

    private readonly Dictionary<Guid, ProfileItem> _items = [];
    private readonly Dictionary<Guid, ProfileMod> _mods = [];

    private readonly List<Guid> _placed = [];

    private readonly HashSet<Guid> _held = [];

    private readonly HashSet<ProviderItemId> _asked = [];

    private Dictionary<Guid, IReadOnlyList<Guid>> _layers = [];
    private IReadOnlyList<Guid> _global = [];
    private CancellationToken _loads;

    private int _switches;
    private bool _listing;

    private bool _losing;
    private bool _summarizing;

    public ObservableCollection<ProfileItem> Rows { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial string ListTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string? ListEmptyText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(Title), nameof(IsChosenSelected), nameof(PrimaryText), nameof(ShowsPrimary), nameof(PrimaryReason),
        nameof(CanPrimary), nameof(CanDelete))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand), nameof(DuplicateCommand), nameof(StartRenameCommand), nameof(StartDeleteCommand))]
    public partial ProfileItem? SelectedRow { get; set; }

    public bool HasSelection => SelectedRow is not null;

    public string Title => SelectedRow?.Name ?? "";

    public bool IsChosenSelected => SelectedRow is not null && SelectedRow.Profile.Id == state.Snapshot.Chosen?.Id;

    [ObservableProperty]
    public partial RichText Line { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ThumbnailSource> Cover { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<StatsFigure> Figures { get; private set; } = [];

    [ObservableProperty]
    public partial string Note { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMods))]
    public partial IReadOnlyList<ProfileMod> Mods { get; private set; } = [];

    public bool HasMods => Mods.Count > 0;

    [ObservableProperty]
    public partial bool IsBare { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ProfileMod> Rest { get; private set; } = [];

    [ObservableProperty]
    public partial RichText RestText { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial bool HasRest { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestAction))]
    public partial bool IsRestShown { get; set; }

    public string RestAction => IsRestShown ? Strings.Common_Hide : Strings.Profiles_ShowRest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlways))]
    public partial IReadOnlyList<ProfileMod> Always { get; private set; } = [];

    public bool HasAlways => Always.Count > 0;

    public string PrimaryText => IsChosenSelected ? Strings.Launch_SolveIt : Strings.Profiles_Use;

    public bool ShowsPrimary => !IsChosenSelected || state.Snapshot is { IsDeploying: false, Plan.Plan.IsEmpty: false };

    public string? PrimaryReason => SelectedRow is not null && state.Snapshot.Chosen is null ? Strings.Profiles_ChooseTheDeadlockInstallationTo : null;

    public bool CanPrimary => SelectedRow is not null && PrimaryReason is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingName), nameof(IsNamingNew), nameof(IsNamingSelected), nameof(NameAction))]
    public partial NameEdit Editing { get; private set; }

    [ObservableProperty]
    public partial string EditingName { get; set; } = "";

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    public bool IsEditingName => Editing != NameEdit.None;

    public bool IsNamingNew => Editing == NameEdit.New;

    public bool IsNamingSelected => Editing is NameEdit.Duplicate or NameEdit.Rename;

    public string NameAction => Editing switch
    {
        NameEdit.New => Strings.Profiles_CreateProfile,
        NameEdit.Duplicate => Strings.Profiles_CreateCopy,
        _ => Strings.Profiles_SaveName,
    };

    public bool CanDelete => SelectedRow is not null && state.Snapshot.Profiles.Count > 1;

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Identifying { get; private set; } = Task.CompletedTask;

    internal Task Switching { get; private set; } = Task.CompletedTask;

    public void Reveal(Guid profileId)
    {
        Search = "";
        SelectedRow = Rows.FirstOrDefault(row => row.Profile.Id == profileId) ?? SelectedRow;
    }

    internal override void ReturnToStart()
    {
        CancelEditing();
        Search = "";
        SelectedRow = Rows.FirstOrDefault(row => row.Profile.Id == state.Snapshot.Chosen?.Id) ?? SelectedRow;
        IsRestShown = false;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        var unsure = _mods.Values.Where(mod => mod.IsUnsure || (mod.Release is not null && mod.Thumbnail is null)).ToList();
        state.PropertyChanged += OnStateChanged;
        Show(state.Snapshot);
        Identify(unsure);
        state.Refresh();
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        CancelEditing();
        Settle();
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
                NameEdit.New => await create.ExecuteAsync(EditingName, _loads),
                NameEdit.Duplicate when SelectedRow is { } source => await duplicate.ExecuteAsync(source.Profile.Id, EditingName, _loads),
                NameEdit.Rename when SelectedRow is { } renamed => await rename.ExecuteAsync(renamed.Profile.Id, EditingName, _loads),
                _ => null,
            };
            CancelEditing();
            Notice = null;
            await RefreshAsync();
            if (profile is not null)
            {
                Reveal(profile.Id);
            }
        }
        catch (ProfileNameException exception)
        {
            NameError = FailureTexts.Of(exception);
        }
        catch (ProfileNotFoundException exception)
        {
            CancelEditing();
            Notice = FailureTexts.Of(exception);
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private void CancelEditing()
    {
        Editing = NameEdit.None;
        NameError = null;
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void StartDelete()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        CancelEditing();
        var after = IsChosenSelected ? Strings.Profiles_ItIsTheSelectedProfile
            : InGameOf(state.Snapshot) == row.Profile.Id ? Localized.Format(Strings.Profiles_WhatIsInTheGameBelongs, state.Snapshot.Chosen?.Name)
            : "";
        IReadOnlyList<Profile> successors = IsChosenSelected ? [.. state.Snapshot.Profiles.Where(profile => profile.Id != row.Profile.Id)] : [];
        overlays.Open(new ProfileDeleteRoute(row.Name, Localized.Format(Strings.Profiles_WhatIsLost, row.Name, ProfileTexts.Mods(LayerOf(row).Count), after),
            successors, successor => DeleteAsync(row.Profile.Id, successor)));
    }

    private async Task DeleteAsync(Guid profileId, Profile? successor)
    {
        try
        {
            var deleted = await delete.ExecuteAsync(profileId, successor?.Id, _loads);
            await apply.RequestAsync();
            await RefreshAsync();
            Reveal(deleted.Chosen.Id);
            Notice = null;
        }
        catch (Exception exception) when (exception is ProfileDeletionRefusedException or ProfileNotFoundException)
        {
            Notice = FailureTexts.Of(exception);
            await RefreshAsync();
        }
    }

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
                await choose.ExecuteAsync(row.Profile.Id, _loads);
                applying = await apply.RequestAsync();
            }
            catch (ProfileNotFoundException exception)
            {
                Notice = FailureTexts.Of(exception);
                await RefreshAsync();
                return;
            }

            await RefreshAsync();
        }

        if (!applying)
        {
            overlays.Open(installations.NeedsWritePermission ? new WritePermissionRoute() : new PlanReviewRoute());
        }
    }

    [RelayCommand]
    private void AddMods() => IsRestShown = true;

    [RelayCommand]
    private void ToggleRest() => IsRestShown = !IsRestShown;

    [RelayCommand]
    private void Explore() => navigator.NavigateTo(new ExploreRoute());

    [RelayCommand]
    private void OpenMod(ProfileMod mod) => navigator.NavigateTo(new LibraryRoute(), mod.EntryId);

    internal static void Switch(ProfileMod mod)
    {
        if (mod is { CanSwitch: true, NeedsDecision: false })
        {
            mod.IsOn = !mod.IsOn;
        }
    }

    partial void OnSearchChanged(string value) => ShowRows();

    partial void OnSelectedRowChanged(ProfileItem? value)
    {
        if (_listing)
        {
            return;
        }

        if (!_losing)
        {
            Notice = null;
        }

        if (IsNamingSelected)
        {
            CancelEditing();
        }

        IsRestShown = false;
        Settle();
        Arrange();
        Summarize();
    }

    partial void OnIsRestShownChanged(bool value)
    {
        if (!value)
        {
            _held.Clear();
        }

        Arrange();
    }

    private void Settle()
    {
        _placed.Clear();
        _held.Clear();
    }

    private void StartEditing(NameEdit mode, string name)
    {
        NameError = null;
        EditingName = name;
        Editing = mode;
    }

    private string FreeName(string stem)
    {
        var taken = state.Snapshot.Profiles.Select(profile => profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = stem.Length > Profile.MaxNameLength ? stem[..Profile.MaxNameLength].TrimEnd() : stem;
        for (var number = 2; taken.Contains(name); number++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{stem} {number}");
        }

        return name;
    }

    private async Task RefreshAsync()
    {
        state.Refresh();
        await state.Refreshing;
        await Loading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Show(state.Snapshot);
        }
    }

    private void Show(AppSnapshot snapshot)
    {
        foreach (var profile in snapshot.Profiles)
        {
            if (_items.TryGetValue(profile.Id, out var item))
            {
                item.Profile = profile;
            }
            else
            {
                _items.Add(profile.Id, new ProfileItem(profile));
            }
        }

        foreach (var gone in _items.Keys.Except(snapshot.Profiles.Select(profile => profile.Id)).ToList())
        {
            _items.Remove(gone);
        }

        var added = new List<ProfileMod>();
        foreach (var entry in snapshot.Entries)
        {
            if (!_mods.TryGetValue(entry.Id, out var mod) || !mod.IsOf(entry))
            {
                Forget(entry.Id);
                _mods[entry.Id] = mod = new ProfileMod(entry);
                mod.Switched += OnSwitched;
                added.Add(mod);
            }
        }

        foreach (var gone in _mods.Keys.Except(snapshot.Entries.Select(entry => entry.Id)).ToList())
        {
            Forget(gone);
        }

        ShowRows();
        Identify(added);
        Loading = LoadAsync(snapshot);
    }

    private void Forget(Guid entryId)
    {
        if (_mods.Remove(entryId, out var mod))
        {
            mod.Switched -= OnSwitched;
        }
    }

    private void ShowRows()
    {
        var snapshot = state.Snapshot;
        var term = Search.Trim();
        var selected = SelectedRow;
        var rows = snapshot.Profiles.Where(profile => profile.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .Select(profile => _items.GetValueOrDefault(profile.Id)).OfType<ProfileItem>().ToList();
        if (!rows.SequenceEqual(Rows))
        {
            _listing = true;
            Rows.Clear();
            foreach (var row in rows)
            {
                Rows.Add(row);
            }

            SelectedRow = selected;
            _listing = false;
        }

        ListTitle = snapshot.Profiles.Count == 1 ? Strings.Profiles_One : Localized.Format(Strings.Profiles_Count, snapshot.Profiles.Count);
        ListEmptyText = Rows.Count > 0 ? null : term.Length > 0 ? Strings.Profiles_NoneFound : Strings.Profiles_ChooseTheDeadlockInstallationTo;
        _losing = selected is not null && snapshot.Profiles.All(profile => profile.Id != selected.Profile.Id);
        SelectedRow = selected is not null && Rows.Contains(selected) ? selected
            : Rows.FirstOrDefault(row => row.Profile.Id == snapshot.Chosen?.Id) ?? Rows.FirstOrDefault();
        _losing = false;
        foreach (var name in (string[])[nameof(Title), nameof(IsChosenSelected), nameof(PrimaryText), nameof(ShowsPrimary), nameof(PrimaryReason), nameof(CanPrimary),
            nameof(CanDelete)])
        {
            OnPropertyChanged(name);
        }

        PrimaryCommand.NotifyCanExecuteChanged();
        StartDeleteCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadAsync(AppSnapshot snapshot)
    {
        var switches = _switches;
        var (layers, global) = await Task.Run(() =>
        {
            var always = profiles.GlobalLayer();
            return (snapshot.Profiles.ToDictionary(profile => profile.Id,
                profile => new ChosenLayers(always, profiles.Draft(profile.Id)).EntriesOf(Layer.Profile)), always.Entries);
        }, _loads);
        if (switches != _switches || !ReferenceEquals(snapshot, state.Snapshot))
        {
            return;
        }

        _layers = layers;
        _global = global;
        Arrange();
        Summarize();
    }

    private IReadOnlyList<Guid> LayerOf(ProfileItem row) => _layers.GetValueOrDefault(row.Profile.Id) ?? [];

    private void Arrange()
    {
        var known = SelectedRow is { } row && _layers.ContainsKey(row.Profile.Id);
        var chosen = known ? LayerOf(SelectedRow!) : [];
        var on = chosen.ToHashSet();
        var always = _global.ToHashSet();
        var facts = state.Snapshot.Facts;
        foreach (var (id, mod) in _mods)
        {
            mod.Show(on.Contains(id), facts.GetValueOrDefault(id)?.CannotChoose);
        }

        _held.RemoveWhere(id => !on.Contains(id));
        _placed.RemoveAll(id => !_mods.ContainsKey(id) || always.Contains(id));
        _placed.AddRange(chosen.Where(id => _mods.ContainsKey(id) && !_held.Contains(id)).Except(_placed).ToList());
        var placed = _placed.ToHashSet();
        var rest = !known ? [] : _mods.Values.Where(mod => !placed.Contains(mod.EntryId) && !always.Contains(mod.EntryId)).ToList();
        var off = rest.Count(mod => !mod.IsOn);
        HasRest = rest.Count > 0;
        RestText = RichText.Format(Strings.Profiles_RestCount, ProfileTexts.Mods(off));
        IsBare = known && _placed.Count == 0 && on.Count == 0;
        Mods = Same(Mods, [.. _placed.Select(id => _mods[id])]);
        Rest = Same(Rest, IsRestShown ? [.. rest.OrderBy(mod => mod.Name, StringComparer.CurrentCultureIgnoreCase)] : []);
        Always = Same(Always, [.. _global.Select(id => _mods.GetValueOrDefault(id)).OfType<ProfileMod>()]);
    }

    private static IReadOnlyList<T> Same<T>(IReadOnlyList<T> before, IReadOnlyList<T> now) => before.SequenceEqual(now) ? before : now;

    private void Summarize()
    {
        var snapshot = state.Snapshot;
        var inGame = InGameOf(snapshot);
        foreach (var item in _items.Values.Where(item => _layers.ContainsKey(item.Profile.Id)))
        {
            var mods = LayerOf(item).Select(id => _mods.GetValueOrDefault(id)).OfType<ProfileMod>().ToList();
            var inUse = item.Profile.Id == snapshot.Chosen?.Id;
            var pending = inUse && snapshot.Plan is { Plan.IsEmpty: false };
            item.Kind = pending ? StatusKind.Pending
                : inUse && snapshot.Plan is null ? StatusKind.Unchecked
                : inUse || inGame == item.Profile.Id ? StatusKind.Applied
                : StatusKind.Prepared;
            item.Tag = inUse ? Strings.Profiles_InUse : inGame == item.Profile.Id ? Strings.Common_InGame : Strings.Profiles_Saved;
            item.Context = ProfileTexts.Context(mods.Count, HeroesOf(mods), pending);
            item.Tiles = Same(item.Tiles, [.. mods.OrderBy(mod => mod.Thumbnail is null).Select(mod => new ProfileTile(mod.Thumbnail, mod.Initials))
                .DefaultIfEmpty(new ProfileTile(null, "")).Take(ProfileItem.TileCount)]);
            if (item == SelectedRow)
            {
                Line = ProfileTexts.Line(item.Profile, snapshot, mods.Count);
                Cover = Same(Cover, [.. mods.Select(mod => mod.Thumbnail).OfType<ThumbnailSource>().Take(CoverCount)]);
                Figures = Same(Figures, FiguresOf(mods));
                Note = inUse ? Strings.Profiles_ChosenNote : ProfileTexts.Activation(item.Profile, snapshot.Chosen, snapshot.InGame, [.. mods.Select(mod => mod.EntryId)]);
            }
        }
    }

    private static int HeroesOf(IEnumerable<ProfileMod> mods) => mods.Select(mod => mod.Hero).OfType<string>().Distinct(StringComparer.Ordinal).Count();

    private static List<StatsFigure> FiguresOf(List<ProfileMod> mods)
    {
        (int Count, string Label)[] counted =
        [
            (mods.Count(mod => mod.Kind == CatalogKind.Skin), Strings.Explore_TypeSkins),
            (mods.Count(mod => mod.Kind == CatalogKind.Hud), Strings.Explore_KindHud),
            (mods.Count(mod => mod.IsSound), Strings.Explore_Sounds),
            (mods.Count(mod => mod.Kind == CatalogKind.Model), Strings.Explore_TypeModels),
            (HeroesOf(mods), Strings.Filters_Heroes),
        ];
        return [
            Figure(mods.Count, Strings.Explore_SectionMods),
            .. counted.Where(figure => figure.Count > 0).Select(figure => Figure(figure.Count, figure.Label)),
            .. mods.Count == 0 ? [] : (StatsFigure[])[new StatsFigure(Formats.Size(mods.Sum(mod => mod.Bytes)), Strings.Common_Size)],
        ];

        static StatsFigure Figure(int count, string label) => new(Formats.Count(count), label);
    }

    private static Guid? InGameOf(AppSnapshot snapshot) => (snapshot.InGame as InGameProfile.Saved)?.Revision.Profile.Id;

    private async void OnSwitched(ProfileMod mod, bool on)
    {
        if (SelectedRow is { } row)
        {
            _switches++;
            if (on && !_placed.Contains(mod.EntryId))
            {
                _held.Add(mod.EntryId);
            }

            await (Switching = SwitchAsync(Switching, row.Profile.Id, mod.EntryId, on));
        }
    }

    private async Task SwitchAsync(Task before, Guid profileId, Guid entryId, bool on)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        try
        {
            await edit.ExecuteAsync(on ? (await ranks.ExecuteAsync(CancellationToken.None)).Activate(entryId) : new DeactivateEntry(entryId), profileId, CancellationToken.None);
            Notice = null;
            if (profileId == state.Snapshot.Chosen?.Id)
            {
                await apply.RequestAsync();
            }
        }
        catch (InvalidOperationException exception)
        {
            Notice = exception is EntryNotChoosableException refused ? FailureTexts.Of(refused)
                : Localized.Format(Strings.Library_YourSelectionWasNotChanged, FailureTexts.Of(exception));
        }
        finally
        {
            _switches++;
            state.Refresh();
        }
    }

    private void Identify(List<ProfileMod> mods)
    {
        if (mods.Count > 0)
        {
            Identifying = Task.WhenAll(Identifying, IdentifyAsync(mods));
        }
    }

    private async Task IdentifyAsync(List<ProfileMod> mods)
    {
        await Task.WhenAll(mods.Select(DescribeAsync));
        var unsure = mods.Where(mod => mod.IsUnsure && _asked.Add(mod.Release!.Item)).ToList();
        if (unsure.Count == 0)
        {
            return;
        }

        try
        {
            await foreach (var found in images.TagsAsync([.. unsure.Select(mod => mod.Release!.Item)], CancellationToken.None))
            {
                await Task.WhenAll(unsure.Where(mod => found.ContainsKey(mod.Release!.Item)).Select(DescribeAsync));
            }
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }
    }

    private async Task DescribeAsync(ProfileMod mod)
    {
        if (mod.Release is not { } release)
        {
            return;
        }

        try
        {
            mod.Thumbnail ??= await images.ForAsync(release, CancellationToken.None);
            if (await images.PublicationAsync(release, CancellationToken.None) is { } publication)
            {
                mod.Identify(publication.Hero, publication.Kind, images.HeadOf(publication.HeroIcon));
            }

            SummarizeSoon();
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }
    }

    private void SummarizeSoon()
    {
        if (_summarizing)
        {
            return;
        }

        _summarizing = true;
        Dispatcher.UIThread.Post(() =>
        {
            _summarizing = false;
            Summarize();
        }, DispatcherPriority.Background);
    }
}
