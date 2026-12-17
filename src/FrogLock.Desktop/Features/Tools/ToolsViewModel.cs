using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Tools;

public sealed record ToolOption(string Name, string Description);

public sealed class ToolsViewModel(ForeignFilesViewModel foreignFiles) : ScreenViewModel
{
    public static IReadOnlyList<ToolOption> Tools =>
        [new(Strings.Tools_ForeignFiles, Strings.Tools_WhatIsInTheGameAnd)];

    public ToolOption SelectedTool { get; set; } = Tools[0];

    public ForeignFilesViewModel ForeignFiles { get; } = foreignFiles;

    protected override void OnActivated(CancellationToken loads) => ForeignFiles.Activate(loads);

    protected override void OnDeactivated() => ForeignFiles.Deactivate();
}
