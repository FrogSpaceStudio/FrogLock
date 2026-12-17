using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Library;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class PickerRow : ObservableObject
{
    private readonly string _stateText;

    private PickerRow(string name, string size, string date, StatusKind state, string stateText, bool canToggle, bool isChecked)
    {
        Name = name;
        Size = size;
        Date = date;
        State = state;
        _stateText = stateText;
        CanToggle = canToggle;
        IsChecked = isChecked;
    }

    public bool IsSet { get; private init; }

    public string Name { get; }

    public string Size { get; }

    public string Date { get; }

    public StatusKind State { get; }

    public string StateText => Set is null || !CanToggle ? _stateText : IsCurrent ? Strings.FilePicker_Current : IsChecked ? Strings.Common_Chosen : Strings.FilePicker_Available;

    public bool CanToggle { get; }

    public bool ShowsBox => CanToggle || IsSet;

    public bool ShowsState => IsCurrent || !CanToggle;

    public bool ReservesState { get; internal set; }

    public bool ShowsDate { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(StateText))]
    public partial bool IsChecked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RankText), nameof(OrderName))]
    public partial int Rank { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OrderName))]
    public partial int RankOf { get; set; }

    public string RankText => Rank > 0 ? Rank.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";

    public string OrderName => Localized.Format(Strings.FilePicker_OrderRow, Rank, RankOf, Name);

    public DownloadableFile? File { get; private init; }

    public VpkSet? Set { get; private init; }

    public Sha256? Package { get; private init; }

    public bool IsCurrent { get; private init; }

    public string AccessibleName => IsSet
        ? Localized.Format(Strings.FilePicker_Set, Name, Size, StateText, (IsChecked ? Strings.FilePicker_ChosenForUse : CanToggle ? Strings.FilePicker_NotChosenSpaceChoosesIt : Strings.FilePicker_CannotBeChosen))
        : Localized.Format(Strings.FilePicker_File, Name, Size, Date, StateText, (CanToggle ? IsChecked ? Strings.FilePicker_MarkedForDownload : Strings.FilePicker_NotMarkedSpaceMarksIt : ""));

    public static PickerRow Downloadable(DownloadableFile file) => file.IsRar
        ? new(file.Name, Formats.Size(file.Size), DateOf(file.Added), StatusKind.Failed, Strings.FilePicker_RarNotSupported, canToggle: false, isChecked: false) { File = file }
        : new(file.Name, Formats.Size(file.Size), DateOf(file.Added), StatusKind.Prepared, Strings.FilePicker_Available, canToggle: true, isChecked: false) { File = file };

    public static PickerRow Queued(string name, long size, DateTimeOffset? added) =>
        new(name, Formats.Size(size), DateOf(added), StatusKind.InProgress, Strings.FilePicker_Queued, canToggle: false, isChecked: true);

    public static PickerRow Downloaded(string name, long size, DateTimeOffset? added, bool approved, Sha256 package) =>
        new(name, Formats.Size(size), DateOf(added), approved ? StatusKind.Prepared : StatusKind.ReviewRequired,
            approved ? Strings.FilePicker_Downloaded : Strings.Common_ReviewRequired, canToggle: false, isChecked: true) { Package = package };

    public static PickerRow Choice(VpkSet set, bool current) =>
        new(NameOf(set.Members.Select(member => (member.Label, member.Chunk)).ToList()), Formats.Size(set.Size), "",
            StatusKind.Prepared, Strings.FilePicker_Available, canToggle: true, isChecked: current) { Set = set, IsSet = true, IsCurrent = current };

    public static PickerRow Incomplete(IReadOnlyList<(IReadOnlyList<string> Label, int? Chunk)> files, long size, int missing) =>
        new(NameOf(files), Formats.Size(size), "", StatusKind.MissingContent,
            missing == 1 ? Strings.FilePicker_OnePartMissing : Localized.Format(Strings.FilePicker_PartsMissing, missing), canToggle: false, isChecked: false)
        {
            IsSet = true,
        };

    private static string NameOf(IReadOnlyList<(IReadOnlyList<string> Label, int? Chunk)> files)
    {
        var first = files.Count > 0 && files[0].Label.Count > 0 ? string.Join('/', files[0].Label) : Strings.FilePicker_TheFileItself;
        var chunks = files.Count(file => file.Chunk is not null);
        return chunks switch
        {
            0 => first,
            1 => Localized.Format(Strings.FilePicker_1Chunk, first),
            _ => Localized.Format(Strings.FilePicker_Chunks, first, chunks),
        };
    }

    private static string DateOf(DateTimeOffset? added) => added is { } date ? Formats.Date(date) : "";
}
