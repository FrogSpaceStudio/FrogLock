using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed class ApplyWaiting(AppState state, ApplyChosen apply)
{
    public async Task<bool> ExecuteAsync()
    {
        state.Refresh();
        await state.Refreshing;
        return state.Snapshot.Plan is { Plan.IsEmpty: false } && await apply.RequestAsync(automatic: true);
    }
}
