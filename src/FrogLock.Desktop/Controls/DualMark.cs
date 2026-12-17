using System.Globalization;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public enum AppliedMark
{
    NotApplied,
    Applied,

    Unmounted,
}

public enum DiskObservation
{
    Matches,
    ChangedOutside,
    MissingFromGame,
    Unchecked,
}

public sealed class DualMark : TemplatedControl
{
    public static readonly StyledProperty<bool> IsChosenProperty =
        AvaloniaProperty.Register<DualMark, bool>(nameof(IsChosen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> CanChooseProperty =
        AvaloniaProperty.Register<DualMark, bool>(nameof(CanChoose), defaultValue: true);

    public static readonly StyledProperty<AppliedMark> AppliedProperty =
        AvaloniaProperty.Register<DualMark, AppliedMark>(nameof(Applied));

    public static readonly StyledProperty<DiskObservation> ObservedProperty =
        AvaloniaProperty.Register<DualMark, DiskObservation>(nameof(Observed), defaultValue: DiskObservation.Unchecked);

    public static readonly DirectProperty<DualMark, bool> IsPendingProperty =
        AvaloniaProperty.RegisterDirect<DualMark, bool>(nameof(IsPending), mark => mark.IsPending);

    private bool _isPending;

    public bool IsChosen
    {
        get => GetValue(IsChosenProperty);
        set => SetValue(IsChosenProperty, value);
    }

    public bool CanChoose
    {
        get => GetValue(CanChooseProperty);
        set => SetValue(CanChooseProperty, value);
    }

    public AppliedMark Applied
    {
        get => GetValue(AppliedProperty);
        set => SetValue(AppliedProperty, value);
    }

    public DiskObservation Observed
    {
        get => GetValue(ObservedProperty);
        set => SetValue(ObservedProperty, value);
    }

    public bool IsPending
    {
        get => _isPending;
        private set => SetAndRaise(IsPendingProperty, ref _isPending, value);
    }

    public static bool Diverges(bool chosen, AppliedMark applied) =>
        applied != AppliedMark.Unmounted && chosen != (applied == AppliedMark.Applied);

    public static string Describe(bool chosen, AppliedMark applied, DiskObservation observed, DateTimeOffset? checkedAt)
    {
        var appliedText = applied switch
        {
            AppliedMark.Applied => Strings.Controls_Applied,
            AppliedMark.NotApplied => Strings.Controls_NotApplied,
            AppliedMark.Unmounted => Strings.Controls_Unmounted,
            _ => throw new ArgumentOutOfRangeException(nameof(applied), applied, null),
        };
        var observedText = observed switch
        {
            DiskObservation.Matches => Strings.Controls_Matches,
            DiskObservation.ChangedOutside => Strings.Controls_ChangedOutsideFrogLock,
            DiskObservation.MissingFromGame => Strings.Controls_MissingFromGame,
            DiskObservation.Unchecked => Strings.Common_NotChecked,
            _ => throw new ArgumentOutOfRangeException(nameof(observed), observed, null),
        };
        var checkedText = observed != DiskObservation.Unchecked && checkedAt is { } at
            ? Localized.Format(Strings.Controls_CheckedAt, at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture))
            : "";
        return Localized.Format(Strings.Controls_InGameOnDisk, (chosen ? Strings.Common_Chosen : Strings.Common_NotChosen), appliedText, observedText, checkedText);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsChosenProperty || change.Property == AppliedProperty)
        {
            IsPending = Diverges(IsChosen, Applied);
        }
    }
}
