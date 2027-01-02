using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Library;
using FrogLock.Core.Migration;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed partial class DownloadedModsViewModel(DownloadedModsState state, InstallationState installations, LibraryImages images, Overlays overlays)
    : ObservableObject
{
    private readonly Dictionary<ModManager, ModGroup> _others = [];
    private ModGroup? _own;
    private ModGroup? _loose;

    private DownloadedMods? _seen;

    private OwnMods? _measured;
    private CancellationToken _loads;
    private bool _isShown;

    private int _looks;

    private (ModGroup Group, int Index)? _next;

    [ObservableProperty]
    public partial IReadOnlyList<ModGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial long? Bytes { get; private set; }

    [ObservableProperty]
    public partial bool IsMeasuring { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string Total { get; private set; } = Strings.Settings_Measuring;

    [ObservableProperty]
    public partial string? CountText { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<double> Bar { get; private set; } = [0, 0, 0, 0, 0];

    [ObservableProperty]
    public partial string Spoken { get; private set; } = Strings.Settings_Measuring;

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    public partial bool OffersInstallation { get; private set; }

    [ObservableProperty]
    public partial bool OffersGame { get; private set; }

    [ObservableProperty]
    public partial string? Result { get; private set; }

    public event Action<object>? FocusRequested;

    internal Action? OpenGame { get; set; }

    internal Task Looking { get; private set; } = Task.CompletedTask;

    internal void Enter(CancellationToken loads)
    {
        _loads = loads;
        _isShown = true;
        state.PropertyChanged += OnStateChanged;
        installations.PropertyChanged += OnInstallationsChanged;
        Refresh();
    }

    internal void Leave()
    {
        _isShown = false;
        _next = null;
        foreach (var group in _others.Values.Append(_own).Append(_loose).OfType<ModGroup>())
        {
            group.IsOpen = false;
        }

        state.PropertyChanged -= OnStateChanged;
        installations.PropertyChanged -= OnInstallationsChanged;
        state.Forget();
    }

    internal async Task MeasureAsync(CancellationToken cancellationToken)
    {
        var seen = _seen;
        var (own, bytes) = await Task.Run(state.Measure, cancellationToken);
        if (_seen != seen || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Bytes = bytes;
        if (_seen is null)
        {
            _measured = own;
            Groups = [ShowOwn(own)];
            Refresh();
        }
    }

    internal Task LookAsync() => Looking = LookOnceAsync(++_looks, _loads);

    private async Task LookOnceAsync(int look, CancellationToken cancellationToken)
    {
        var seen = await state.LookAsync(cancellationToken);
        if (look != _looks || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Show(seen);
        foreach (var row in Groups.SelectMany(group => group.Rows).Where(row => row.Image is null).ToList())
        {
            if (row.Item is { } item)
            {
                row.Image = await images.OnDiskAsync(item, cancellationToken);
            }
        }
    }

    private void Show(DownloadedMods seen)
    {
        _seen = seen;
        var others = seen.Others?.Mods ?? [];
        var groups = new List<ModGroup> { ShowOwn(seen.Own) };
        foreach (var manager in ListOtherMods.Order)
        {
            if (others.Where(mod => mod.Manager == manager).ToList() is { Count: > 0 } mods)
            {
                var group = _others.TryGetValue(manager, out var known) ? known : _others[manager] = new ModGroup(this, manager, MigrationNameOf(manager));
                group.Show(mods);
                groups.Add(group);
            }
        }

        if (others.Where(mod => mod.Manager is null).ToList() is { Count: > 0 } loose)
        {
            _loose ??= new ModGroup(this, null, Strings.Settings_OtherOrigin);
            _loose.Show(loose);
            groups.Add(_loose);
        }

        if (!Groups.SequenceEqual(groups))
        {
            Groups = groups;
        }

        var bytes = groups.Sum(group => group.Bytes);
        var count = groups.Sum(group => group.Rows.Count);
        Bytes = bytes;
        Total = Formats.Size(bytes);
        CountText = count == 1 ? Strings.Settings_InOneMod : Localized.Format(Strings.Settings_InMods, Formats.Count(count));
        Bar = [seen.Own.Bytes, .. ListOtherMods.Order.Cast<ModManager?>().Append(null)
            .Select(manager => (double)others.Where(mod => mod.Manager == manager).Sum(mod => mod.Size))];
        Spoken = string.Join(". ", groups.Where(group => group.Bytes > 0).Select(group => Localized.Format(Strings.Filters_Named, group.Name, group.Size)).Prepend($"{Total} {CountText}"));
        IsEmpty = count == 0 && bytes == 0 && seen.Others is not null;
        IsMeasuring = false;
        Refresh();
        if (_next is { } next && state.Removal is not { IsRunning: true })
        {
            _next = null;
            FocusRequested?.Invoke(groups.Contains(next.Group) ? next.Group.NearestTo(next.Index) : groups[0]);
        }
    }

    private ModGroup ShowOwn(OwnMods own)
    {
        _own ??= new ModGroup(this, null, "FrogLock") { IsOwn = true };
        _own.Show(own);
        return _own;
    }

    private void Refresh()
    {
        var blocked = state.Blocked();
        var removal = state.Removal;
        foreach (var group in Groups)
        {
            group.Refresh(blocked, removal);
        }

        var notes = new List<string>();
        OffersInstallation = _seen?.Unseen == OthersUnseen.NoInstallation;
        OffersGame = blocked == OthersBlock.NotAllowed && Groups.Any(group => !group.IsOwn);
        switch (_seen?.Unseen)
        {
            case OthersUnseen.NoInstallation:
                notes.Add(Strings.Settings_OthersNoInstallation);
                break;
            case OthersUnseen.NoIsolation:
                notes.Add(Strings.Settings_OthersNeedIsolation);
                break;
            case OthersUnseen.NotReadable:
                notes.Add(Strings.Settings_OthersNotReadable);
                break;
        }

        notes.AddRange((_seen?.Others?.NotRead ?? []).Select(manager => Localized.Format(Strings.Settings_ManagerNotRead, MigrationNameOf(manager))));
        if (OffersGame && installations.Capabilities is { } capabilities && CapabilityTexts.Reason(capabilities.Apply) is { Length: > 0 } reason)
        {
            notes.Add(reason);
        }

        if (!Notes.SequenceEqual(notes))
        {
            Notes = notes;
        }

        Result = removal is { IsRunning: false } ? DownloadedModsTexts.Result(removal) : null;
        RemoveAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveAll))]
    private void RemoveAll() => Ask(new ModsToRemove(_seen!.Own.Mods, true, _seen.Others?.Mods ?? []), Groups[0], 0);

    private bool CanRemoveAll() => _seen is not null && Groups.Any(group => group.HasAnything) && Groups.All(group => group.CanRemove || !group.HasAnything);

    [RelayCommand]
    private void ChooseInstallation() => overlays.Open(new OnboardingRoute());

    [RelayCommand]
    private void GoToGame() => OpenGame?.Invoke();

    internal void Ask(ModsToRemove what, ModGroup from, int index)
    {
        if ((_seen ?? (_measured is { } own ? new DownloadedMods(own, null) : null)) is { } seen)
        {
            what = what with { Installation = seen.Installation };
            overlays.Open(new RemoveModsRoute(what, seen, state.Blocked(), () => RemoveAsync(what, from, index)));
        }
    }

    private Task RemoveAsync(ModsToRemove what, ModGroup from, int index)
    {
        _next = (from, index);
        var removing = state.RemoveAsync(what);
        FocusRequested?.Invoke(from);
        return removing;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DownloadedModsState.Removal) || !_isShown)
        {
            return;
        }

        Refresh();
        if (state.Removal is { IsRunning: false })
        {
            _ = LookAsync();
        }
    }

    private void OnInstallationsChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    internal static string MigrationNameOf(ModManager? manager) => manager is null ? Strings.Settings_OtherOrigin : Migration.MigrationTexts.NameOf(manager);
}

public sealed partial class ModGroup(DownloadedModsViewModel screen, ModManager? manager, string name) : ObservableObject
{
    private OwnMods? _own;
    private IReadOnlyList<OtherMod> _mods = [];

    public ModManager? Manager => manager;

    public bool IsOwn { get; init; }

    public bool IsLoose => !IsOwn && manager is null;

    public bool IsHideout => manager == ModManager.Hideout;

    public bool IsDeadlockModManager => manager == ModManager.DeadlockModManager;

    public bool IsGrimoire => manager == ModManager.Grimoire;

    public string Name => name;

    public string Initial { get; } = Formats.Initials(name) is { Length: > 0 } letters ? letters[..1] : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial string Line { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Size), nameof(Spoken))]
    public partial long Bytes { get; private set; }

    public string Size => Formats.Size(Bytes);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows), nameof(ShowsRows))]
    public partial IReadOnlyList<DownloadedModRow> Rows { get; private set; } = [];

    public bool HasRows => Rows.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRows))]
    public partial bool IsOpen { get; set; }

    public bool ShowsRows => IsOpen && HasRows;

    [ObservableProperty]
    public partial string? Blocked { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveAllCommand), nameof(RemoveCommand))]
    public partial bool CanRemove { get; private set; }

    public string Spoken => $"{Name}. {Line}. {Size}";

    public string RemoveAllName => Localized.Format(Strings.Filters_Named, Strings.Settings_RemoveAll, Name);

    internal bool HasAnything => HasRows || Bytes > 0;

    internal void Show(OwnMods own)
    {
        _own = own;
        Bytes = own.Bytes;
        ShowRows([.. own.Mods.Select(mod => new DownloadedModRow(this, mod.Entry.Id.ToString(), mod.Entry.Name, mod.Entry.Release?.Item, mod.Size,
            mod.InGame ? Strings.Common_InGame : Strings.Library_Deactivated))]);
    }

    internal void Show(IReadOnlyList<OtherMod> mods)
    {
        _mods = mods;
        Bytes = mods.Sum(mod => mod.Size);
        ShowRows([.. mods.Select(mod => new DownloadedModRow(this, mod.Files[0].Path, mod.Name, mod.Item, mod.Size, DownloadedModsTexts.State(mod)))]);
    }

    private void ShowRows(List<DownloadedModRow> rows)
    {
        var known = Rows.ToDictionary(row => row.Key);
        for (var index = 0; index < rows.Count; index++)
        {
            if (known.TryGetValue(rows[index].Key, out var before) && before.IsSameAs(rows[index]))
            {
                rows[index] = before;
            }
        }

        if (!Rows.SequenceEqual(rows))
        {
            Rows = rows;
        }
    }

    internal void Refresh(OthersBlock blocked, ModRemoval? removal)
    {
        Blocked = IsOwn ? null : blocked switch
        {
            OthersBlock.GameNotClosed => Strings.Settings_CloseDeadlockToRemove,
            OthersBlock.NotAllowed => Strings.Settings_CannotRemoveOthers,
            _ => null,
        };
        var isRemoving = removal is { IsRunning: true };
        Line = isRemoving && IsIn(removal!.What) ? DownloadedModsTexts.Progress(removal)
            : DownloadedModsTexts.Line(Rows.Count, _own?.Mods.Count(mod => mod.InGame) ?? _mods.Count(mod => mod.IsLoaded), _own?.LeftoverBytes ?? 0);
        CanRemove = !isRemoving && Blocked is null && HasAnything;
    }

    private bool IsIn(ModsToRemove what) => IsOwn ? what.Own.Count > 0 || what.Leftovers : what.Others.Any(mod => mod.Manager == manager);

    internal object NearestTo(int index) => ShowsRows ? Rows[Math.Clamp(index, 0, Rows.Count - 1)] : this;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveAll() => screen.Ask(_own is { } own ? new ModsToRemove(own.Mods, true, []) : new ModsToRemove([], false, _mods), this, 0);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove(DownloadedModRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var index = Rows.ToList().IndexOf(row);
        if (index >= 0)
        {
            screen.Ask(_own is { } own ? new ModsToRemove([own.Mods[index]], false, []) : new ModsToRemove([], false, [_mods[index]]), this, index);
        }
    }
}

public sealed partial class DownloadedModRow(ModGroup group, string key, string name, ProviderItemId? item, long bytes, string state) : ObservableObject
{
    internal string Key => key;

    internal ProviderItemId? Item => item;

    public string Name => name;

    public string Initials { get; } = Formats.Initials(name);

    [ObservableProperty]
    public partial ThumbnailSource? Image { get; internal set; }

    public string State => state;

    public string Size { get; } = Formats.Size(bytes);

    public string Spoken => $"{Name}. {State}. {Size}";

    public string RemoveName => Localized.Format(Strings.Profiles_DeleteNamed, Name);

    public IRelayCommand<DownloadedModRow> RemoveCommand => group.RemoveCommand;

    internal bool IsSameAs(DownloadedModRow other) => Key == other.Key && Name == other.Name && State == other.State && Size == other.Size && Item == other.Item;
}
