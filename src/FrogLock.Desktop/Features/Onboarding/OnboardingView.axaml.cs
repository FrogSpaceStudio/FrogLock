using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class OnboardingView : UserControl
{
    public OnboardingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is OnboardingViewModel onboarding)
            {
                onboarding.PickFolder = PickFolderAsync;
            }
        };
    }

    public static string Steamapps => "steamapps";

    public static string Common => "common";

    public static string Game => "Deadlock";

    public static string GameFolder => "game";

    public static string Citadel => "citadel";

    private async Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.Onboarding_ChooseTheDeadlockFolder,
            AllowMultiple = false,
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
}
