using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class ModSwitchView : UserControl
{
    public static readonly StyledProperty<string?> ProfileTextProperty = AvaloniaProperty.Register<ModSwitchView, string?>(nameof(ProfileText));

    public static readonly StyledProperty<ICommand?> SeeFilesCommandProperty = AvaloniaProperty.Register<ModSwitchView, ICommand?>(nameof(SeeFilesCommand));

    public ModSwitchView() => InitializeComponent();

    public string? ProfileText
    {
        get => GetValue(ProfileTextProperty);
        set => SetValue(ProfileTextProperty, value);
    }

    public ICommand? SeeFilesCommand
    {
        get => GetValue(SeeFilesCommandProperty);
        set => SetValue(SeeFilesCommandProperty, value);
    }
}
