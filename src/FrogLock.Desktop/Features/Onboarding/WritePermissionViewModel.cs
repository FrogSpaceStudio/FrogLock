using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class WritePermissionViewModel(WritePermissionRoute route, InstallationState installations, UpdateSetting update,
    Overlays overlays, ApplyWaiting applyWaiting, ILogger<WritePermissionViewModel> logger) : ScreenViewModel
{
    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AllowAsync()
    {
        Failure = null;
        try
        {
            await installations.DecideWritesAsync(granted: true, CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            Failure = Localized.Format(Strings.Settings_CouldNotSave, Strings.Settings_WriteToYourInstallations, FailureTexts.Of(exception));
            return;
        }

        await AnswerAsync(allowed: true);
        if (route.Answer is null)
        {
            await applyWaiting.ExecuteAsync();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task NotNowAsync() => AnswerAsync(allowed: false);

    protected override void OnDeactivated() => route.Answer?.TrySetResult(false);

    private async Task AnswerAsync(bool allowed)
    {
        try
        {
            await update.ExecuteAsync(SettingsRegistry.WritePermissionAnswered, true, CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            AnswerNotSavedLog(logger, exception);
        }

        route.Answer?.TrySetResult(allowed);
        overlays.Close();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo apuntar la respuesta al permiso para escribir en el juego")]
    private static partial void AnswerNotSavedLog(ILogger logger, Exception exception);
}
