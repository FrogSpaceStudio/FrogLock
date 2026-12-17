using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Library;

public enum BulkAction
{
    Activate,

    Deactivate,

    Approve,

    Remove,
}

public sealed record BulkItemResult(Guid EntryId, string Name, string? Failure)
{
    public bool Succeeded => Failure is null;

    public string Text => $"{Name}: {Failure}";
}

public sealed record BulkOutcome(BulkAction Action, IReadOnlyList<BulkItemResult> Items)
{
    public IReadOnlyList<BulkItemResult> Failed => [.. Items.Where(item => !item.Succeeded)];

    public int Done => Items.Count(item => item.Succeeded);

    public bool HasFailures => Items.Any(item => !item.Succeeded);

    public StatusKind Kind => !HasFailures ? StatusKind.Applied : Done > 0 ? StatusKind.Pending : StatusKind.Failed;

    public string Summary
    {
        get
        {
            if (!HasFailures)
            {
                return Localized.Format(Strings.Library_Of, Items.Count, Items.Count, Verb);
            }

            var failed = Failed.Count;
            return failed == 1
                ? Localized.Format(Strings.Library_Of1Failed, Done, Items.Count, Verb)
                : Localized.Format(Strings.Library_OfFailed, Done, Items.Count, Verb, failed);
        }
    }

    public string Detail => (Action, HasFailures) switch
    {
        (BulkAction.Activate, false) => Strings.Library_TheyAreInTheProfile,
        (BulkAction.Activate, true) => Strings.Library_TheOnesThatFailedStay,
        (BulkAction.Deactivate, false) => Strings.Library_TheyLeaveTheGameOn,
        (BulkAction.Deactivate, true) => Strings.Library_TheOnesThatFailedStayChosen,
        (BulkAction.Approve, false) => Strings.Library_TheyCanNowBeChosen,
        (BulkAction.Approve, true) => Strings.Library_TheOnesThatFailedStayBlocked,
        (BulkAction.Remove, false) => Strings.Library_NoFileWasDeletedWhat,
        (_, true) => Strings.Library_TheOnesThatFailedStayIn,
        _ => "",
    };

    public BulkOutcome Merge(IReadOnlyList<BulkItemResult> retried)
    {
        ArgumentNullException.ThrowIfNull(retried);
        var latest = retried.ToDictionary(item => item.EntryId);
        return this with { Items = [.. Items.Select(item => latest.GetValueOrDefault(item.EntryId, item))] };
    }

    private string Verb => Action switch
    {
        BulkAction.Activate => Strings.Library_Chosen,
        BulkAction.Deactivate => Strings.Library_RemovedFromTheProfile,
        BulkAction.Approve => Strings.Library_Approved,
        _ => Strings.Library_RemovedFromTheLibrary,
    };
}

public sealed record BulkConfirmation(BulkAction Action, IReadOnlyList<LibraryRow> Targets)
{
    public bool IsRemove => Action == BulkAction.Remove;

    public bool IsApprove => Action == BulkAction.Approve;

    public string Title => Action == BulkAction.Remove
        ? Localized.Format(Strings.Library_RemoveFromTheLibrary, Count)
        : Localized.Format(Strings.Library_ApproveTheFilesOf, Count);

    public string Body
    {
        get
        {
            if (Action == BulkAction.Approve)
            {
                return Strings.Library_YouApproveWhatTheCurrent;
            }

            var chosen = Targets.Count(row => row.IsChosen);
            var chosenText = chosen == 0 ? "" : chosen == 1
                ? Strings.Library_TheChosenOneLeavesThe
                : Localized.Format(Strings.Library_TheChosenOnesLeaveThe, chosen);
            return Localized.Format(Strings.Library_NoFileIsDeletedNow, chosenText);
        }
    }

    public string ConfirmText => Action == BulkAction.Remove ? Localized.Format(Strings.Library_RemoveFromTheLibrary, Count) : Localized.Format(Strings.Library_Approve, Count);

    private string Count => Targets.Count == 1 ? Localized.Format(Strings.Common_Quoted, Targets[0].Name) : Localized.Format(Strings.Library_Mods, Targets.Count);
}
