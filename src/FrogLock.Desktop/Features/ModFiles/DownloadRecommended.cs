using FrogLock.Core.Catalog;
using FrogLock.Core.Library;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModFiles;

public sealed partial class DownloadRecommended(GetModDetail detail, InstallFromProvider install, AppState state, ILogger<DownloadRecommended> logger)
{
    private readonly Dictionary<ProviderItemId, Asking> _asking = [];

    public async Task<bool> ExecuteAsync(CatalogCard card, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(card);
        var item = card.Item.Id;
        if (!_asking.TryGetValue(item, out var asking))
        {
            asking = _asking[item] = new Asking();
        }

        asking.Tell(card);
        return await (asking.Answer ??= AskAsync(item)) || cancellationToken.IsCancellationRequested;
    }

    public void Mark(IEnumerable<CatalogCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (_asking.Count == 0)
        {
            return;
        }

        foreach (var card in cards)
        {
            _asking.GetValueOrDefault(card.Item.Id)?.Tell(card);
        }
    }

    private async Task<bool> AskAsync(ProviderItemId item)
    {
        try
        {
            return IsOnItsWay(item) || await QueueAsync(item);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            AskFailedLog(logger, exception, item);
            return false;
        }
        finally
        {
            if (_asking.Remove(item, out var asked))
            {
                asked.End();
            }
        }
    }

    private async Task<bool> QueueAsync(ProviderItemId item)
    {
        var page = (await detail.ExecuteAsync(item, CancellationToken.None)).Profile;
        if (page.Freshness.IsFallback || CollectionPlan.OptionsOf(page.Release) is not [var recommended, ..])
        {
            return false;
        }

        await install.ExecuteAsync(page.Release, page.Item.Name, [recommended], CancellationToken.None, pickedByFrogLock: true);
        state.Refresh();
        await state.Refreshing;
        return true;
    }

    private bool IsOnItsWay(ProviderItemId item) =>
        state.Snapshot.Unfinished.Any(operation => state.Snapshot.DownloadOf(operation)?.Source.Item == item);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo pedir el archivo recomendado de {Item}")]
    private static partial void AskFailedLog(ILogger logger, Exception exception, ProviderItemId item);

    private sealed class Asking
    {
        private readonly HashSet<CatalogCard> _cards = [];

        public Task<bool>? Answer { get; set; }

        public void Tell(CatalogCard card)
        {
            _cards.Add(card);
            card.IsAsked = true;
        }

        public void End()
        {
            foreach (var card in _cards)
            {
                card.IsAsked = false;
            }
        }
    }
}
