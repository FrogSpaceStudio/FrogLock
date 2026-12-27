using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Features.Config;

public sealed partial class SettingResultsView : UserControl
{
    public static readonly StyledProperty<ICommand?> AddAsCustomProperty = AvaloniaProperty.Register<SettingResultsView, ICommand?>(nameof(AddAsCustom));

    public SettingResultsView() => InitializeComponent();

    public ICommand? AddAsCustom
    {
        get => GetValue(AddAsCustomProperty);
        set => SetValue(AddAsCustomProperty, value);
    }

    internal ListBox List => ResultsList;
}
