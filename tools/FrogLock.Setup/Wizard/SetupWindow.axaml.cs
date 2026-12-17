using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Setup.Wizard;

internal sealed partial class SetupWindow : Window
{
    private SetupViewModel? _model;

    public SetupWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_model is not null)
        {
            _model.CloseRequested -= OnCloseRequested;
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = DataContext as SetupViewModel;
        if (_model is not null)
        {
            _model.CloseRequested += OnCloseRequested;
            _model.PropertyChanged += OnModelChanged;
            NameTheCloseButton();
        }

        base.OnDataContextChanged(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_model?.IsWorking == true)
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => NameTheCloseButton();

    private void NameTheCloseButton()
    {
        if (_model is not null && Application.Current is { } application)
        {
            application.Resources["CloseLabel"] = _model.T.Close;
        }
    }
}
