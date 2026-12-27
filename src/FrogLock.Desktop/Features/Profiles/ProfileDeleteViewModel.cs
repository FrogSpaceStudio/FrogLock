using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Profiles;

public sealed record ProfileDeleteRoute(string Name, string Text, IReadOnlyList<Profile> Successors, Func<Profile?, Task> Delete) : Route;

public sealed partial class ProfileDeleteViewModel(ProfileDeleteRoute route, Overlays overlays) : ScreenViewModel
{
    public string Title { get; } = Localized.Format(Strings.Profiles_DeleteNamed, route.Name);

    public string Text => route.Text;

    public IReadOnlyList<Profile> Successors => route.Successors;

    public bool NeedsSuccessor => Successors.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial Profile? Successor { get; set; } = route.Successors.Count > 0 ? route.Successors[0] : null;

    [RelayCommand(CanExecute = nameof(CanConfirm), AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync()
    {
        overlays.Close();
        await route.Delete(Successor);
    }

    private bool CanConfirm() => !NeedsSuccessor || Successor is not null;

    [RelayCommand]
    private void Cancel() => overlays.Close();
}
