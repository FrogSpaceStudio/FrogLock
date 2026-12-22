using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Activity;

public sealed class CollectionMember(ProviderItemId id, string name, StatusKind kind, string status, string? actionText, IRelayCommand? action) : ObservableObject
{
    public ProviderItemId Id { get; } = id;

    public string Name { get; } = name;

    public StatusKind Kind { get; private set; } = kind;

    public string Status { get; private set; } = status;

    public string? ActionText { get; private set; } = actionText;

    public IRelayCommand? Action { get; private set; } = action;

    public ThumbnailSource? Thumbnail { get; internal set; }

    public string? Size { get; internal set; }

    public Guid? Operation { get; internal set; }

    public bool HasAction => Action is not null;

    public bool HasArrived => Kind is StatusKind.Applied or StatusKind.ReviewRequired;

    public bool IsSettled => HasArrived || Kind == StatusKind.Failed;

    public bool NeedsYou => HasAction && Kind is StatusKind.Failed or StatusKind.ReviewRequired;

    internal int Place => Kind switch
    {
        StatusKind.InProgress => 0,
        StatusKind.Unchecked => 1,
        StatusKind.Pending => 2,
        StatusKind.Failed => 3,
        StatusKind.ReviewRequired => 4,
        _ => 5,
    };

    public string AccessibleName => $"{Name}. {Status}{(Size is null ? "" : ". " + Size)}";

    private (StatusKind, string, string?, ThumbnailSource?, string?, Guid?) Says => (Kind, Status, ActionText, Thumbnail, Size, Operation);

    internal void Take(CollectionMember now)
    {
        if (Says == now.Says)
        {
            return;
        }

        (Kind, Status, ActionText, Thumbnail, Size, Operation) = now.Says;
        Action = now.Action;
        OnPropertyChanged(string.Empty);
    }

    internal void Advance(string status)
    {
        if (Status != status)
        {
            Status = status;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }
}

public sealed partial class CollectionProgress(CatalogItem collection, IRelayCommand open) : ObservableObject
{
    public ProviderItemId Id { get; } = collection.Id;

    public string Title { get; } = Localized.Format(Strings.Downloads_FromCollection, collection.Name);

    public IRelayCommand Open { get; } = open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public ObservableCollection<CollectionMember> Members { get; } = [];

    public string AccessibleName => $"{Localized.Format(Strings.Downloads_ShowMods, collection.Name)}. {Summary}";
}
