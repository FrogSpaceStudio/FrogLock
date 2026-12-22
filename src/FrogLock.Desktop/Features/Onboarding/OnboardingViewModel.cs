using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed record InstallationCandidate(GameInstallation Installation, InstallationCapabilities Capabilities)
{
    public string Root => Installation.Root;

    public string Details => Localized.Format(Strings.Common_NativeSteamBuild, Installation.BuildId);

    public bool CanApply => Capabilities.Apply.IsAvailable;

    public StatusKind ApplyStatus => CanApply ? StatusKind.Applied : StatusKind.Failed;

    public string ApplyText => CanApply ? Strings.Common_CanApply : Strings.Common_CannotApply;

    public string ApplyReason => CapabilityTexts.Reason(Capabilities.Apply);

    public bool HasApplyReason => ApplyReason.Length > 0;

    public string AccessibleName => $"{Root}. {Details}. {ApplyText}. {ApplyReason}".TrimEnd(' ', '.') + ".";
}

public sealed partial class OnboardingViewModel(InstallationState installations, DetectInstallations detect, EvaluateCapabilities evaluate, Overlays overlays)
    : ScreenViewModel
{
    private CancellationToken _loads;

    private bool _isGameMissing;

    public override bool FillsWindow => true;

    public ObservableCollection<InstallationCandidate> Candidates { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedReason), nameof(SelectedTone))]
    public partial InstallationCandidate? SelectedCandidate { get; set; }

    public string? SelectedReason => SelectedCandidate is { HasApplyReason: true } candidate ? candidate.ApplyReason : null;

    public StatusTone SelectedTone => SelectedCandidate is { CanApply: false } ? StatusTone.Danger : StatusTone.Info;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNothingFound), nameof(HasCandidates), nameof(Lede))]
    public partial bool IsDetecting { get; private set; }

    [ObservableProperty]
    public partial string? Rejection { get; private set; }

    public bool IsNothingFound => !IsDetecting && Candidates.Count == 0;

    public bool HasCandidates => !IsDetecting && Candidates.Count > 0;

    public string Lede => IsDetecting ? Strings.Onboarding_LookingForSteamInstallations
        : IsNothingFound ? Strings.Onboarding_NotInYourLibraries
        : Strings.Onboarding_ChoosingItWritesNothingTo;

    public string LeaveText => installations.IsMissing || installations.Selected is null ? Strings.Onboarding_Later : Strings.Common_Cancel;

    public Func<CancellationToken, Task<string?>>? PickFolder { get; set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _isGameMissing = installations.IsMissing;
        installations.PropertyChanged += OnInstallationsChanged;
        Loading = DetectAsync(loads);
    }

    protected override void OnDeactivated() => installations.PropertyChanged -= OnInstallationsChanged;

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = false)]
    private Task UseSelectedAsync() => SelectAsync(SelectedCandidate!.Root);

    private bool HasSelection() => SelectedCandidate is not null;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ChooseFolderAsync()
    {
        if (PickFolder is not null && await PickFolder(_loads) is { } folder)
        {
            await SelectAsync(folder);
        }
    }

    [RelayCommand]
    private void Leave() => overlays.Close();

    private async Task SelectAsync(string folder)
    {
        Rejection = null;
        if (await installations.SelectAsync(folder, _loads) is InstallationRejected rejected)
        {
            Rejection = CapabilityTexts.Reason(rejected.Reason, rejected.Detail, rejected.Cause);
        }
        else
        {
            CloseIfOpen();
        }
    }

    private void OnInstallationsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstallationState.Selected) && installations.Selected is not null)
        {
            CloseIfOpen();
        }
        else if (e.PropertyName == nameof(InstallationState.Capabilities) && _isGameMissing)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!installations.IsMissing)
                {
                    CloseIfOpen();
                }
            });
        }
    }

    private void CloseIfOpen()
    {
        if (ReferenceEquals(overlays.Current, this))
        {
            overlays.Close();
        }
    }

    private async Task DetectAsync(CancellationToken cancellationToken)
    {
        IsDetecting = true;
        try
        {
            var current = installations.Selected?.Installation;
            var candidates = await Task.Run(() =>
            {
                var detected = detect.Execute().Installations.OrderByDescending(installation => installation.BuildId).ToList();
                if (current is not null && detected.All(installation => installation.Root != current.Root))
                {
                    detected.Insert(0, current);
                }

                return detected.Select(installation => new InstallationCandidate(installation, evaluate.Execute(installation)))
                    .Where(candidate => candidate.Capabilities.Apply.Reason != CapabilityReason.DeadlockNotFound).ToList();
            }, cancellationToken);
            Candidates.Clear();
            foreach (var candidate in candidates)
            {
                Candidates.Add(candidate);
            }

            SelectedCandidate = Candidates.FirstOrDefault(candidate => candidate.Root == current?.Root) ?? Candidates.FirstOrDefault();
        }
        finally
        {
            IsDetecting = false;
        }
    }
}
