using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.ModFiles;

public enum FileTileState
{
    NotDownloaded,
    Queued,

    Downloading,

    Waiting,
    Paused,
    Failed,

    Idle,

    InUse,

    Chosen,

    ToReview,
    ChosenToReview,

    Blocked,

    ChosenBlocked,

    MissingPart,

    Rar,
}

public sealed record VariantRow(Guid SetId, string Name, string Size, bool IsOn, int Rank, bool CanSwitch, string? Problem)
{
    public string AccessibleName => $"{Name}, {Size}";
}

public sealed partial class FileTile : ObservableObject
{
    internal FileTile(ProviderFileId? file, Sha256? package)
    {
        File = file;
        Package = package;
    }

    public ProviderFileId? File { get; }

    [ObservableProperty]
    public partial Sha256? Package { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Title { get; internal set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string? FileName { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Meta { get; internal set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial FileTileState State { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string StateText { get; internal set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string? Detail { get; internal set; }

    [ObservableProperty]
    public partial string? ProviderChecks { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool CanDownload { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string? DownloadReason { get; internal set; }

    [ObservableProperty]
    public partial bool IsRecommended { get; internal set; }

    [ObservableProperty]
    public partial int Rank { get; internal set; }

    [ObservableProperty]
    public partial IReadOnlyList<VariantRow> Variants { get; internal set; } = [];

    [ObservableProperty]
    public partial bool HasSwitch { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsOn { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool CanSwitch { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string SwitchText { get; internal set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string? SwitchReason { get; internal set; }

    internal Guid? Job { get; set; }

    [ObservableProperty]
    public partial double? Progress { get; internal set; }

    [ObservableProperty]
    public partial string? Figures { get; internal set; }

    public string AccessibleName => string.Join(' ', new[]
    {
        Localized.Format(Strings.ModFiles_Tile, FileName is null ? Title : $"{Title}, {FileName}", Meta, StateText),
        Detail,
        SwitchReason ?? DownloadReason,
        ControlText,
    }.OfType<string>());

    private string? ControlText => State switch
    {
        FileTileState.Queued or FileTileState.Downloading or FileTileState.Waiting => Strings.Common_Cancel,
        FileTileState.NotDownloaded when CanDownload => Strings.ModDetail_Download,
        FileTileState.Paused when CanDownload => Strings.Downloads_Resume,
        FileTileState.Failed when CanDownload => Strings.Common_Retry,
        FileTileState.ChosenToReview or FileTileState.ChosenBlocked when CanSwitch => $"{Strings.Common_Review}, {Strings.ModFiles_StopUsing}",
        FileTileState.ToReview or FileTileState.ChosenToReview or FileTileState.Blocked or FileTileState.ChosenBlocked => Strings.Common_Review,
        _ => !CanSwitch ? null : IsOn ? Strings.ModFiles_StopUsing : SwitchText,
    };

    internal bool IsSameFile(FileTile other) => File is null ? other.File is null && Package == other.Package : File == other.File;

    internal void Take(FileTile now)
    {
        Package = now.Package;
        Title = now.Title;
        FileName = now.FileName;
        Meta = now.Meta;
        State = now.State;
        StateText = now.StateText;
        Detail = now.Detail;
        ProviderChecks = now.ProviderChecks;
        CanDownload = now.CanDownload;
        DownloadReason = now.DownloadReason;
        IsRecommended = now.IsRecommended;
        Rank = now.Rank;
        if (!Variants.SequenceEqual(now.Variants))
        {
            Variants = now.Variants;
        }

        HasSwitch = now.HasSwitch;
        IsOn = now.IsOn;
        CanSwitch = now.CanSwitch;
        SwitchText = now.SwitchText;
        SwitchReason = now.SwitchReason;
        Job = now.Job;
        Progress = now.Progress;
        Figures = now.Figures;
    }
}
