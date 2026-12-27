using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public enum CardState
{
    None,

    Queued,

    Paused,

    Downloading,

    Waiting,

    Checking,

    InLibrary,

    Active,

    NeedsReview,

    Failed,

    Unavailable,
}

internal static class CardStates
{
    public static void MarkChosen(IReadOnlyCollection<CatalogCard> cards, AppSnapshot snapshot)
    {
        if (cards.Count > 0)
        {
            Mark(cards, snapshot, snapshot.Facts.Values.Where(facts => facts.Chosen is not null).Select(facts => facts.EntryId).ToHashSet());
        }
    }

    public static void Mark(IEnumerable<CatalogCard> cards, AppSnapshot snapshot, IReadOnlySet<Guid> activeEntries,
        IReadOnlyDictionary<ProviderItemId, CollectionHold>? holds = null)
    {
        var states = Read(snapshot, activeEntries, holds);
        foreach (var card in cards)
        {
            var (next, operation) = states.GetValueOrDefault(card.Item.Id);
            if (next is CardState.Downloading or CardState.Waiting && card.Operation == operation)
            {
                continue;
            }

            card.Operation = operation;
            card.State = next;
            card.DownloadFraction = next == CardState.Checking ? 1 : null;
        }
    }

    public static void Progress(IEnumerable<CatalogCard> cards, AppSnapshot snapshot, Guid operation, OperationProgress progress)
    {
        (CardState State, double? Fraction)? now = progress switch
        {
            { Phase: OperationPhase.Downloading, Total: > 0 } => (CardState.Downloading, Math.Clamp((double)progress.Completed / progress.Total, 0, 1)),
            { Phase: OperationPhase.Waiting or OperationPhase.ProviderLimited } => (CardState.Waiting, null),
            { Phase: OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving } => (CardState.Checking, 1),
            _ => null,
        };
        if (now is not { } moving || snapshot.Unfinished.FirstOrDefault(known => known.Id == operation) is not { } download
            || snapshot.DownloadOf(download)?.Source.Item is not { } item)
        {
            return;
        }

        var first = snapshot.Unfinished.FirstOrDefault(known => known.State == OperationState.Running && snapshot.DownloadOf(known)?.Source.Item == item);
        if (first is not null && first.Id != operation)
        {
            return;
        }

        foreach (var card in cards.Where(card => card.Item.Id == item))
        {
            card.Operation = operation;
            card.State = moving.State;
            card.DownloadFraction = moving.Fraction;
        }
    }

    public static void CatchUp(AppState state)
    {
        if (state.Snapshot.Unfinished.Any(operation => operation.Kind == OperationKind.Download))
        {
            state.Refresh();
        }
    }

    internal static CardState Of(ProviderItemId item, AppSnapshot snapshot, IReadOnlySet<Guid> activeEntries,
        IReadOnlyDictionary<ProviderItemId, CollectionHold>? holds) => Read(snapshot, activeEntries, holds).GetValueOrDefault(item).State;

    private static Dictionary<ProviderItemId, (CardState State, Guid? Operation)> Read(AppSnapshot snapshot, IReadOnlySet<Guid> activeEntries,
        IReadOnlyDictionary<ProviderItemId, CollectionHold>? holds)
    {
        var states = new Dictionary<ProviderItemId, (CardState State, Guid? Operation)>();
        foreach (var (item, hold) in holds ?? new Dictionary<ProviderItemId, CollectionHold>())
        {
            states[item] = (hold == CollectionHold.NothingToInstall ? CardState.Unavailable : CardState.Failed, null);
        }

        Put(snapshot.FailedOperations.Select(operation => snapshot.DownloadOf(operation)?.Source.Item), CardState.Failed);
        Put(snapshot.Entries.Select(entry => entry.Release?.Item), CardState.InLibrary);
        Put(snapshot.Entries.Where(entry => activeEntries.Contains(entry.Id)).Select(entry => entry.Release?.Item), CardState.Active);
        Put(snapshot.ReviewRequired.Select(entry => entry.Release?.Item), CardState.NeedsReview);
        Put(snapshot.PausedDownloads.Select(job => job.Source.Item), CardState.Paused);
        Put(snapshot.Unfinished.Select(operation => snapshot.DownloadOf(operation)?.Source.Item), CardState.Queued);
        foreach (var operation in snapshot.Unfinished.Where(operation => operation.State == OperationState.Running).Reverse())
        {
            if (snapshot.DownloadOf(operation) is { } job)
            {
                states[job.Source.Item] = (job.State switch
                {
                    DownloadState.Verifying or DownloadState.Completed => CardState.Checking,
                    DownloadState.Waiting => CardState.Waiting,
                    _ => CardState.Downloading,
                }, operation.Id);
            }
        }

        return states;

        void Put(IEnumerable<ProviderItemId?> items, CardState state)
        {
            foreach (var item in items.OfType<ProviderItemId>())
            {
                states[item] = (state, null);
            }
        }
    }
}

public sealed record CollectionTally(int Wanted, int Moving, int Arrived, int Active, int Failed, int Unavailable)
{
    public int Asked => Moving + Arrived + Failed;

    public int Inactive => Arrived - Active;

    public int Total(bool isStarting) => isStarting ? Wanted - Unavailable : Asked;

    public static CollectionTally Of(IEnumerable<CardState> states)
    {
        var all = states.ToList();
        return new CollectionTally(
            Wanted: all.Count,
            Moving: all.Count(state => state is CardState.Queued or CardState.Paused or CardState.Downloading or CardState.Waiting or CardState.Checking),
            Arrived: all.Count(state => state is CardState.InLibrary or CardState.Active or CardState.NeedsReview),
            Active: all.Count(state => state == CardState.Active),
            Failed: all.Count(state => state == CardState.Failed),
            Unavailable: all.Count(state => state == CardState.Unavailable));
    }
}
