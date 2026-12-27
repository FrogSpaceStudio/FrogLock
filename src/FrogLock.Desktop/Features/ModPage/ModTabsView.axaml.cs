using Avalonia.Controls;
using Avalonia.Threading;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class ModTabsView : UserControl
{
    public ModTabsView() => InitializeComponent();

    public void GoToFiles() => Dispatcher.UIThread.Post(PageFiles.GoToTiles, DispatcherPriority.Loaded);

    public void ShowContent() => Dispatcher.UIThread.Post(() => ContentCard.BringIntoView(), DispatcherPriority.Loaded);
}
