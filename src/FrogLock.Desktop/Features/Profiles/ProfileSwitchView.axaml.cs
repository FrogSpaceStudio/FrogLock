using Avalonia.Controls;

namespace FrogLock.Desktop.Features.Profiles;

public sealed partial class ProfileSwitchView : UserControl
{
    public ProfileSwitchView()
    {
        InitializeComponent();
        ProfilesList.DoubleTapped += (_, _) => (DataContext as ProfileSwitchViewModel)?.ChooseCommand.Execute(null);
    }
}
