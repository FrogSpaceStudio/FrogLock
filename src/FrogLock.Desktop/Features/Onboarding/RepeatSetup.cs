using FrogLock.Core.Settings;
using FrogLock.Desktop.Features.Migration;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed class RepeatSetup(InstallationState installations, MigrationState migration, CurrentSettings settings, Overlays overlays)
{
    public async Task<bool> ExecuteAsync(CancellationToken cancellationToken)
    {
        if (installations.Selected is null || installations.IsMissing)
        {
            overlays.Open(new OnboardingRoute());
            return true;
        }

        var asked = installations.NeedsWritePermission;
        if (asked)
        {
            await overlays.ShowAsync(new WritePermissionRoute(), cancellationToken);
        }

        if (!await migration.MayHaveModsAsync())
        {
            return asked;
        }

        if (overlays.Current is null)
        {
            overlays.Open(new ImportModsRoute(IsFirstTime: !settings.Get(SettingsRegistry.LoadsAlone)));
        }

        return true;
    }
}
