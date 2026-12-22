using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class WritePermissionViewModel(WritePermissionRoute route, InstallationState installations, UpdateSetting update,
    Overlays overlays, ApplyWaiting applyWaiting) : ScreenViewModel
{
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AllowAsync()
    {
        await installations.DecideWritesAsync(granted: true, CancellationToken.None);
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
        await update.ExecuteAsync(SettingsRegistry.WritePermissionAnswered, true, CancellationToken.None);
        route.Answer?.TrySetResult(allowed);
        overlays.Close();
    }
}
