using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Order;

public sealed partial class OrderViewModel(AppState state, InstallationState installations, EditDraft edit, INavigator navigator, ApplyChosen apply) : ScreenViewModel
{
    private CancellationToken _loads;
    private Guid? _selected;

    public ReplaceableCollection<OrderItem> Items { get; } = [];

    public OrderLayerHeader GlobalHeader { get; } = new(Layer.Global);

    public OrderLayerHeader ProfileHeader { get; } = new(Layer.Profile);

    public OrderItem? SelectedItem
    {
        get => SelectedRow;
        set
        {
            if (value is OrderRow row)
            {
                SelectedRow = row;
            }
            else
            {
                OnPropertyChanged();
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedItem), nameof(HasSelection), nameof(SelectionText), nameof(MoveLayerText), nameof(MoveLayerReason))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(MoveLayerCommand), nameof(MoveToPositionCommand))]
    public partial OrderRow? SelectedRow { get; private set; }

    public bool HasSelection => SelectedRow is not null;

    public string? SelectionText => SelectedRow is { } row
        ? Localized.Format(Strings.Order_PositionOf, row.Name, OrderRow.LayerName(row.Layer), row.Position + 1, row.LayerCount)
        : null;

    public string MoveLayerText => SelectedRow?.Layer == Layer.Global ? Strings.Order_MoveToProfile : Strings.Order_MoveToGlobal;

    public string? MoveLayerReason => SelectedRow is { Layer: Layer.Profile } && GlobalCount >= SlotAllocator.GlobalCapacity
        ? Localized.Format(Strings.Order_GlobalIsFullOfMove, SlotAllocator.GlobalCapacity, SlotAllocator.GlobalCapacity)
        : null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveToPositionCommand))]
    public partial string PositionInput { get; set; } = "";

    [ObservableProperty]
    public partial string? PositionError { get; private set; }

    [ObservableProperty]
    public partial string? Announcement { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public string? ReadOnlyReason => installations.IsLoaded && installations.Selected is null
        ? Strings.Order_WithoutAnInstallationThereIs
        : null;

    internal Task Moving { get; private set; } = Task.CompletedTask;

    public event Action<OrderRow>? Moved;

    private int GlobalCount => Items.OfType<OrderRow>().Count(row => row.Layer == Layer.Global);

    private bool CanEdit => ReadOnlyReason is null && state.Snapshot.Chosen is not null;

    public void Reveal(Guid entryId)
    {
        _selected = entryId;
        SelectedRow = Items.OfType<OrderRow>().FirstOrDefault(row => row.EntryId == entryId) ?? SelectedRow;
    }

    public Task DropAsync(OrderRow dragged, OrderItem target)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        var to = target switch
        {
            OrderRow row => row.Chosen,
            OrderLayerHeader header => new Placement(header.Layer, 0),
            _ => dragged.Chosen,
        };
        if (to.Layer == Layer.Global && dragged.Layer != Layer.Global && GlobalCount >= SlotAllocator.GlobalCapacity)
        {
            Notice = Localized.Format(Strings.Order_TheOrderDidNotChange, SlotAllocator.GlobalCapacity, SlotAllocator.GlobalCapacity);
            return Task.CompletedTask;
        }

        return to == dragged.Chosen || !CanEdit ? Task.CompletedTask : MoveAsync(dragged, to);
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        state.PropertyChanged += OnStateChanged;
        installations.PropertyChanged += OnInstallationChanged;
        Show(state.Snapshot);
        state.Refresh();
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        installations.PropertyChanged -= OnInstallationChanged;
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private Task MoveUpAsync()
    {
        var row = SelectedRow!;
        return MoveAsync(row, row.Position > 0 ? row.Chosen with { Position = row.Position - 1 } : new Placement(Layer.Global, GlobalCount));
    }

    private bool CanMoveUp() => CanEdit && SelectedRow is { CanMoveUp: true } row && (row.Layer == Layer.Global || row.Position > 0 || MoveLayerReason is null);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private Task MoveDownAsync()
    {
        var row = SelectedRow!;
        return MoveAsync(row, row.Position < row.LayerCount - 1 ? row.Chosen with { Position = row.Position + 1 } : new Placement(Layer.Profile, 0));
    }

    private bool CanMoveDown() => CanEdit && SelectedRow is { CanMoveDown: true };

    [RelayCommand(CanExecute = nameof(CanMoveLayer))]
    private Task MoveLayerAsync()
    {
        var row = SelectedRow!;
        return MoveAsync(row, row.Layer == Layer.Global ? new Placement(Layer.Profile, 0) : new Placement(Layer.Global, GlobalCount));
    }

    private bool CanMoveLayer() => CanEdit && SelectedRow is not null && MoveLayerReason is null;

    [RelayCommand(CanExecute = nameof(CanMoveToPosition))]
    private Task MoveToPositionAsync()
    {
        var row = SelectedRow!;
        if (!int.TryParse(PositionInput.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var position) || position < 1 || position > row.LayerCount)
        {
            PositionError = Localized.Format(Strings.Order_TypeANumberFrom1, row.LayerCount, (row.Layer == Layer.Global ? Strings.Common_Global : Strings.Common_TheProfile), row.LayerCount);
            return Task.CompletedTask;
        }

        PositionError = null;
        PositionInput = "";
        return MoveAsync(row, row.Chosen with { Position = position - 1 });
    }

    private bool CanMoveToPosition() => CanEdit && SelectedRow is not null && PositionInput.Trim().Length > 0;

    [RelayCommand]
    private void OpenList() => navigator.NavigateTo(new LibraryRoute());

    private Task MoveAsync(OrderRow row, Placement to) => Moving = RunAsync(row, to);

    private async Task RunAsync(OrderRow row, Placement to)
    {
        _selected = row.EntryId;
        try
        {
            var chosen = await edit.ExecuteAsync(new MoveEntry(row.EntryId, to.Layer, to.Position), _loads);
            await apply.RequestAsync();
            Notice = null;
            if (chosen.PlacementOf(row.EntryId) is { } now)
            {
                var count = chosen.EntriesOf(now.Layer).Count;
                Announcement = Localized.Format(Strings.Order_PositionOfWaitingToBe, row.Name, now.Position + 1, count, (now.Layer == Layer.Global ? Strings.Common_InGlobal : Strings.Common_InTheProfile));
            }
        }
        catch (InvalidOperationException exception)
        {
            Notice = Localized.Format(Strings.Order_TheOrderDidNotChange2, FailureTexts.Of(exception));
        }
        finally
        {
            state.Refresh();
            await state.Refreshing;
        }

        if (SelectedRow is { } moved && moved.EntryId == row.EntryId)
        {
            Moved?.Invoke(moved);
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Show(state.Snapshot);
        }
    }

    private void OnInstallationChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ReadOnlyReason));
        NotifyCommands();
    }

    internal void Show(AppSnapshot snapshot)
    {
        var names = snapshot.Entries.ToDictionary(entry => entry.Id, entry => entry.Name);
        var chosen = snapshot.Facts.Values
            .Where(facts => facts.Chosen is not null && names.ContainsKey(facts.EntryId))
            .OrderBy(facts => (facts.Chosen!.Value.Layer, facts.Chosen.Value.Position))
            .ToList();
        var counts = chosen.GroupBy(facts => facts.Chosen!.Value.Layer).ToDictionary(group => group.Key, group => group.Count());
        var global = counts.GetValueOrDefault(Layer.Global);
        var profile = counts.GetValueOrDefault(Layer.Profile);
        ShowHeaders(global, profile, snapshot.Chosen?.Name);

        List<OrderItem> items = [GlobalHeader];
        items.AddRange(chosen.Where(facts => facts.Chosen!.Value.Layer == Layer.Global)
            .Select(facts => new OrderRow(facts.EntryId, names[facts.EntryId], facts.Chosen!.Value, global, facts)));
        items.Add(ProfileHeader);
        items.AddRange(chosen.Where(facts => facts.Chosen!.Value.Layer == Layer.Profile)
            .Select(facts => new OrderRow(facts.EntryId, names[facts.EntryId], facts.Chosen!.Value, profile, facts)));
        Items.ReplaceAll(items);
        IsEmpty = chosen.Count == 0;

        SelectedRow = Items.OfType<OrderRow>().FirstOrDefault(row => row.EntryId == _selected);
        NotifyCommands();
    }

    partial void OnSelectedRowChanged(OrderRow? oldValue, OrderRow? newValue)
    {
        PositionError = null;
        if (newValue is null)
        {
            Announcement = null;
            return;
        }

        if (newValue.EntryId != _selected)
        {
            Announcement = null;
            PositionInput = "";
        }

        _selected = newValue.EntryId;
    }

    private void ShowHeaders(int global, int profile, string? profileName)
    {
        GlobalHeader.Text = Localized.Format(Strings.Order_GlobalOfFroglockglobal, global, SlotAllocator.GlobalCapacity);
        GlobalHeader.IsOverCapacity = global > SlotAllocator.GlobalCapacity;
        GlobalHeader.Detail = GlobalHeader.IsOverCapacity
            ? Localized.Format(Strings.Order_DoNotFitThePlan, global - SlotAllocator.GlobalCapacity)
            : global == 0 ? Strings.Order_EmptyWhatYouMoveTo
            : Strings.Order_MountedWithAnyProfileBefore;

        var folder = profile == 0 ? Strings.Order_NoFolderInUse
            : Localized.Format(Strings.Order_FolderOf, Math.Min((profile - 1) / SlotAllocator.SlotsPerFolder + 1, SlotAllocator.Folders), SlotAllocator.Folders);
        ProfileHeader.Text = Localized.Format(Strings.Order_ProfileOf, profile, SlotAllocator.ProfileCapacity, folder);
        ProfileHeader.IsOverCapacity = profile > SlotAllocator.ProfileCapacity;
        var owner = profileName is null ? "" : Localized.Format(Strings.Common_Quoted, profileName) + ". ";
        ProfileHeader.Detail = ProfileHeader.IsOverCapacity
            ? Localized.Format(Strings.Order_DoNotFitThePlanIs, owner, profile - SlotAllocator.ProfileCapacity)
            : profile == 0 ? Localized.Format(Strings.Order_EmptyChooseModsInThe, owner)
            : Localized.Format(Strings.Order_EachProfileKeepsItsOwn, owner);
    }

    private void NotifyCommands()
    {
        OnPropertyChanged(nameof(MoveLayerReason));
        OnPropertyChanged(nameof(SelectionText));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        MoveLayerCommand.NotifyCanExecuteChanged();
        MoveToPositionCommand.NotifyCanExecuteChanged();
    }
}
