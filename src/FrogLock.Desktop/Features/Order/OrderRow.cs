using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Deployment;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Order;

public abstract partial class OrderItem : ObservableObject
{
    public abstract bool IsRow { get; }

    public abstract string AccessibleName { get; }

    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }
}

public sealed partial class OrderLayerHeader(Layer layer) : OrderItem
{
    public Layer Layer { get; } = layer;

    public override bool IsRow => false;

    public override string AccessibleName => $"{Text}. {Detail}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    public partial bool IsOverCapacity { get; set; }
}

public sealed class OrderRow : OrderItem
{
    public OrderRow(Guid entryId, string name, Placement chosen, int layerCount, EntryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        EntryId = entryId;
        Name = name;
        Chosen = chosen;
        LayerCount = layerCount;
        Fits = chosen.Position < SlotAllocator.CapacityOf(chosen.Layer);
        SlotText = Fits && SlotAllocator.SlotOf(chosen.Layer, chosen.Position) is var slot
            ? string.Create(CultureInfo.InvariantCulture, $"{slot.FolderName}/pak{slot.Number:00}")
            : Strings.Order_NoSlot;
        (AppliedText, AppliedName) = facts.Game switch
        {
            InGame.Applied applied => (PlaceText(applied.At), Localized.Format(Strings.Order_AppliedAt, PlaceText(applied.At))),
            InGame.NotApplied => (Strings.Order_NotApplied, Strings.Order_NotAppliedYet),
            _ => (Strings.Common_NotChecked2, Strings.Common_NotChecked),
        };
        (Status, StatusText) = facts.Game switch
        {
            _ when !Fits => (StatusKind.Failed, Strings.Order_NoRoom),
            InGame.Applied { Disk: DiskState.Missing } => (StatusKind.MissingFromGame, null),
            InGame.Applied { Disk: DiskState.ChangedOutside } => (StatusKind.ChangedOutside, null),
            _ when facts.Pending == PendingChange.Add => (StatusKind.Pending, Strings.Common_PendAdd),
            _ when facts.Pending == PendingChange.Move => (StatusKind.Pending, Strings.Common_PendMove),
            InGame.Applied => (StatusKind.Applied, (string?)null),
            InGame.NotChecked => (StatusKind.Unchecked, null),
            _ => (StatusKind.Prepared, null),
        };
    }

    public Guid EntryId { get; }

    public string Name { get; }

    public Placement Chosen { get; }

    public int LayerCount { get; }

    public Layer Layer => Chosen.Layer;

    public int Position => Chosen.Position;

    public string PositionText => (Position + 1).ToString(CultureInfo.InvariantCulture);

    public bool Fits { get; }

    public string SlotText { get; }

    public string AppliedText { get; }

    public StatusKind Status { get; }

    public string? StatusText { get; }

    public bool CanMoveUp => Layer == Layer.Profile || Position > 0;

    public bool CanMoveDown => Layer == Layer.Global || Position < LayerCount - 1;

    public override bool IsRow => true;

    public override string AccessibleName => Localized.Format(Strings.Order_PositionOfInTheGame, Name, LayerName(Layer), Position + 1, LayerCount, (Fits ? Localized.Format(Strings.Order_Slot, SlotText) : Strings.Order_NoRoomInTheLayer), AppliedName, StatusText ?? StatusPill.TextOf(Status));

    private string AppliedName { get; }

    internal static string LayerName(Layer layer) => layer == Layer.Global ? Strings.Common_Global : Strings.Order_Profile;

    private static string PlaceText(Placement at) => Localized.Format(Strings.Order_LayerPosition, LayerName(at.Layer), at.Position + 1);
}
