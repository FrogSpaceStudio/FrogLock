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

    public bool IsSet => Set is not null;

    public string Name { get; }

    public string Size { get; }

    public string Date { get; }

    public StatusKind State { get; }

    public string StateText => !IsSet ? _stateText : IsChecked ? Strings.Common_Chosen : Strings.FilePicker_Available;

    public bool CanToggle { get; }

    public bool ShowsBox => CanToggle || IsSet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(StateText))]
    public partial bool IsChecked { get; set; }

    public DownloadableFile? File { get; private init; }

    public VpkSet? Set { get; private init; }

    public Sha256? Package { get; private init; }

    public string AccessibleName => IsSet
        ? Localized.Format(Strings.FilePicker_Set, Name, Size, StateText, IsChecked ? Strings.FilePicker_ChosenForUse : Strings.FilePicker_NotChosenSpaceChoosesIt)
        : Localized.Format(Strings.FilePicker_File, Name, Size, Date, StateText, (CanToggle ? IsChecked ? Strings.FilePicker_MarkedForDownload : Strings.FilePicker_NotMarkedSpaceMarksIt : ""));

    public static PickerRow Downloadable(DownloadableFile file) => file.IsRar
        ? new(file.Name, Formats.Size(file.Size), DateOf(file.Added), StatusKind.Failed, Strings.FilePicker_RarNotSupported, canToggle: false, isChecked: false) { File = file }
        : new(file.Name, Formats.Size(file.Size), DateOf(file.Added), StatusKind.Prepared, Strings.FilePicker_Available, canToggle: true, isChecked: false) { File = file };

    public static PickerRow Queued(string name, long size, DateTimeOffset? added) =>
        new(name, Formats.Size(size), DateOf(added), StatusKind.InProgress, Strings.FilePicker_Queued, canToggle: false, isChecked: true);

    public static PickerRow Downloaded(string name, long size, DateTimeOffset? added, bool approved, Sha256 package) =>
        new(name, Formats.Size(size), DateOf(added), approved ? StatusKind.Prepared : StatusKind.ReviewRequired,
            approved ? Strings.FilePicker_Downloaded : Strings.Common_ReviewRequired, canToggle: false, isChecked: true) { Package = package };

    public static PickerRow Choice(VpkSet set) =>
        new(NameOf(set), Formats.Size(set.Size), "", StatusKind.Prepared, Strings.FilePicker_Available, canToggle: true, isChecked: false) { Set = set };

    private static string NameOf(VpkSet set)
    {
        var first = set.Members is [{ Label.Count: > 0 } member, ..] ? string.Join('/', member.Label) : Strings.FilePicker_TheFileItself;
        var chunks = set.Members.Count(part => part.Chunk is not null);
        return chunks switch
        {
            0 => first,
            1 => Localized.Format(Strings.FilePicker_1Chunk, first),
            _ => Localized.Format(Strings.FilePicker_Chunks, first, chunks),
        };
    }

    private static string DateOf(DateTimeOffset? added) => added is { } date ? Formats.Date(date) : "";
}
