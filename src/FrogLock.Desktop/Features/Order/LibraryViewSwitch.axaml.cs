using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Order;

public enum LibraryViewKind
{
    List,
    Order,
}

public sealed record LibraryViewChoice(LibraryViewKind Kind, string Text, string AccessibleName);

public sealed partial class LibraryViewSwitch : UserControl
{
    public static readonly StyledProperty<LibraryViewKind> SelectedProperty =
        AvaloniaProperty.Register<LibraryViewSwitch, LibraryViewKind>(nameof(Selected));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<LibraryViewSwitch, ICommand?>(nameof(Command));

    private bool _resetting;

    public LibraryViewSwitch()
    {
        InitializeComponent();
        Show();
        Choices.SelectionChanged += (_, _) => OnChosen();
    }

    public LibraryViewKind Selected
    {
        get => GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedProperty)
        {
            Show();
        }
    }

    private void Show()
    {
        _resetting = true;
        Choices.ItemsSource = new[]
        {
            new LibraryViewChoice(LibraryViewKind.List, Strings.Order_List, Selected == LibraryViewKind.List ? Strings.Order_ListViewCurrent : Strings.Order_ListViewTheWholeLibrary),
            new LibraryViewChoice(LibraryViewKind.Order, Strings.Common_Order, Selected == LibraryViewKind.Order ? Strings.Order_OrderViewCurrent : Strings.Order_OrderViewChosenModsIn),
        };
        Choices.SelectedIndex = (int)Selected;
        _resetting = false;
    }

    private void OnChosen()
    {
        if (_resetting || Choices.SelectedIndex == (int)Selected || Choices.SelectedIndex < 0)
        {
            return;
        }

        _resetting = true;
        Choices.SelectedIndex = (int)Selected;
        _resetting = false;
        if (Command is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
