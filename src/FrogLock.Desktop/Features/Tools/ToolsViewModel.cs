using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Desktop.Features.Activity;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Tools;

public sealed record ToolOption(string Name, string Description);

public sealed partial class ToolsViewModel : ScreenViewModel
{
    public ToolsViewModel(ForeignFilesViewModel foreignFiles, ActivityViewModel gameChanges)
    {
        ForeignFiles = foreignFiles;
        GameChanges = gameChanges;
        gameChanges.ShowForeignFiles = () => SelectedTool = Tools[0];
    }

    public static IReadOnlyList<ToolOption> Tools =>
        [new(Strings.Tools_ForeignFiles, Strings.Tools_WhatIsInTheGameAnd), new(Strings.Tools_GameChanges, Strings.Tools_WhatFrogLockDidInTheGame)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedContent))]
    public partial ToolOption SelectedTool { get; set; } = Tools[0];

    public ForeignFilesViewModel ForeignFiles { get; }

    public ActivityViewModel GameChanges { get; }

    public object SelectedContent => SelectedTool == Tools[1] ? GameChanges : ForeignFiles;

    protected override void OnActivated(CancellationToken loads)
    {
        ForeignFiles.Activate(loads);
        GameChanges.Activate();
        ShowFirst();
    }

    internal override void ReturnToStart()
    {
        GameChanges.ReturnToStart();
        ShowFirst();
    }

    private void ShowFirst() => SelectedTool = Tools[GameChanges.Attention.Count > 0 ? 1 : 0];

    protected override void OnDeactivated()
    {
        ForeignFiles.Deactivate();
        GameChanges.Deactivate();
    }
}
