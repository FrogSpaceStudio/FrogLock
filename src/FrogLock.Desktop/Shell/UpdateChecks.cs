using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Library.Updates;

namespace FrogLock.Desktop.Shell;

public sealed partial class UpdateChecks(CheckForUpdates check) : ObservableObject
{
    private readonly Dictionary<Guid, UpdateOffer> _offers = [];

    public event Action? Changed;

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    public UpdateOffer? For(Guid entryId) => _offers.GetValueOrDefault(entryId);

    public void Record(UpdateOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        _offers[offer.EntryId] = offer;
        Changed?.Invoke();
    }

    public async Task<UpdateOffer?> CheckAsync(Guid entryId, CancellationToken cancellationToken)
    {
        IsChecking = true;
        try
        {
            if (await check.ExecuteAsync(entryId, cancellationToken) is not { } offer)
            {
                return null;
            }

            if (offer.State != UpdateState.CouldNotCheck || For(entryId)?.Current is null)
            {
                Record(offer);
            }

            return offer;
        }
        finally
        {
            IsChecking = false;
        }
    }
}
