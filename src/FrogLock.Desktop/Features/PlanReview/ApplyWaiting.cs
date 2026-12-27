using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed partial class ApplyWaiting(AppState state, ApplyChosen apply, ILogger<ApplyWaiting> logger)
{
    public async Task<bool?> ExecuteAsync()
    {
        try
        {
            state.Refresh();
            await state.Refreshing;
            return state.Snapshot.Plan is { Plan.IsEmpty: false } && await apply.RequestAsync(automatic: true);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotAskedLog(logger, exception);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo pedir que se aplique lo pendiente")]
    private static partial void NotAskedLog(ILogger logger, Exception exception);
}
