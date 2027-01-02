using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Library;

public sealed record SwitchResult(bool IsSaved, string? Notice);

public sealed partial class SwitchMod(EditDraft edit, ReadLoadRanks ranks, ApplyChosen apply, AppState state, ILogger<SwitchMod> logger)
{
    private Task _last = Task.CompletedTask;

    public Task<SwitchResult> ExecuteAsync(Guid entryId, bool on) => Queue(entryId, on, profileId: null);

    public Task<SwitchResult> ExecuteAsync(Guid entryId, bool on, Guid profileId) => Queue(entryId, on, profileId);

    private Task<SwitchResult> Queue(Guid entryId, bool on, Guid? profileId)
    {
        var switching = RunAsync(_last, entryId, on, profileId);
        _last = switching;
        return switching;
    }

    private async Task<SwitchResult> RunAsync(Task before, Guid entryId, bool on, Guid? profileId)
    {
        var isSaved = false;
        try
        {
            await before;
            DraftOrder order = on ? (await ranks.ExecuteAsync(CancellationToken.None)).Activate(entryId) : new DeactivateEntry(entryId);
            await edit.ExecuteAsync(order, profileId, CancellationToken.None);
            isSaved = true;
            if (profileId is null || profileId == state.Snapshot.Chosen?.Id)
            {
                await apply.RequestAsync();
            }

            return new SwitchResult(true, null);
        }
        catch (EntryNotChoosableException exception)
        {
            return new SwitchResult(false, FailureTexts.Of(exception));
        }
        catch (ProfileNotFoundException exception) when (!isSaved)
        {
            return new SwitchResult(false, FailureTexts.Of(exception));
        }
#pragma warning disable CA1031
        catch (Exception exception) when (isSaved)
        {
            NotAppliedLog(logger, exception);
            return new SwitchResult(true, Strings.Library_SavedNotApplied);
        }
        catch (InvalidOperationException exception)
        {
            return new SwitchResult(false, Localized.Format(Strings.Library_YourSelectionWasNotChanged, FailureTexts.Of(exception)));
        }
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotSavedLog(logger, exception);
            return new SwitchResult(false, Localized.Format(Strings.Library_YourSelectionWasNotChanged, Strings.Library_CouldNotSave));
        }
        finally
        {
            state.Refresh();
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo guardar si el mod está activado")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "El mod quedó guardado, pero no se pudo pedir que se aplique")]
    private static partial void NotAppliedLog(ILogger logger, Exception exception);
}
