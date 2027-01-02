using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class ImageViewerViewModel(ModPageViewModel page, Overlays overlays) : ScreenViewModel
{
    public ModPageViewModel Page => page;

    public override bool SitsOnVeil => true;

    [RelayCommand]
    private void Close() => overlays.Close();

    [RelayCommand]
    private void PlayVideo()
    {
        overlays.Close();
        page.PlayVideoCommand.Execute(null);
    }
}
