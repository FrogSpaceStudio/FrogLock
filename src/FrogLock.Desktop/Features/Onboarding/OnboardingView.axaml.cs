using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed partial class OnboardingView : UserControl
{
    private OnboardingViewModel? _onboarding;

    public OnboardingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_onboarding is not null)
            {
                _onboarding.PropertyChanged -= OnOnboardingChanged;
            }

            _onboarding = DataContext as OnboardingViewModel;
            if (_onboarding is not null)
            {
                _onboarding.PickFolder = PickFolderAsync;
                _onboarding.PropertyChanged += OnOnboardingChanged;
            }
        };
    }

    protected override void OnLoaded(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FocusHeading(DispatcherPriority.Background);
    }

    private void OnOnboardingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.Step))
        {
            FocusHeading(DispatcherPriority.Loaded);
        }
    }

    private void FocusHeading(DispatcherPriority priority) =>
        Dispatcher.UIThread.Post(() => StepHeading.Focus(NavigationMethod.Unspecified), priority);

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
