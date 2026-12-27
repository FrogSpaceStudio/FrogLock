using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public sealed record StorageShare(string Name, long Bytes, string Size);

public sealed partial class StorageShares : ObservableObject
{
    [ObservableProperty]
    public partial bool IsMeasuring { get; private set; } = true;

    [ObservableProperty]
    public partial string Total { get; private set; } = Strings.Settings_Measuring;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Values))]
    public partial IReadOnlyList<StorageShare> Shares { get; private set; } = Split(0, 0, 0, 0, _ => "");

    public IReadOnlyList<double> Values => [.. Shares.Select(share => (double)share.Bytes)];

    [ObservableProperty]
    public partial string Spoken { get; private set; } = Strings.Settings_Measuring;

    public void Show(long store, long thumbnails, long catalog, long index)
    {
        Shares = Split(store, thumbnails, catalog, index, Formats.Size);
        Total = Formats.Size(Shares.Sum(share => share.Bytes));
        Spoken = Localized.Format(Strings.Settings_StorageSpoken, [Total, .. Shares.SelectMany(share => new[] { share.Name, share.Size })]);
        IsMeasuring = false;
    }

    private static StorageShare[] Split(long store, long thumbnails, long catalog, long index, Func<long, string> size) =>
    [
        new(Strings.Settings_ModStore, store, size(store)),
        new(Strings.Settings_ThumbnailCache, thumbnails, size(thumbnails)),
        new(Strings.Settings_CatalogCache, catalog, size(catalog)),
        new(Strings.Settings_VPKIndex, index, size(index)),
    ];
}
