using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using FrogLock.Core.AppUpdate;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Settings;

public sealed class AppUpdateSettingItem : SettingItem
{
    private static readonly string[] _derived =
    [
        nameof(PillKind), nameof(PillText), nameof(Detail), nameof(Notes), nameof(HasNotes), nameof(Notice), nameof(HasNotice),
        nameof(ShowsUpdate), nameof(CanUpdate), nameof(IsDownloading), nameof(ProgressValue), nameof(ProgressText), nameof(CanCheck),
    ];

    public AppUpdateSettingItem(AppUpdateState state)
        : base(SettingsSection.Updates, Strings.AppUpdate_Title, Strings.AppUpdate_Consequence, Strings.AppUpdate_Keywords)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        state.PropertyChanged += OnStateChanged;
    }

    public AppUpdateState State { get; }

    private ReleaseManifest? Available => State.Available;

    public StatusKind PillKind => State.Phase switch
    {
        AppUpdatePhase.Checking or AppUpdatePhase.Downloading or AppUpdatePhase.Closing => StatusKind.InProgress,
        _ => State.Last?.Status switch
        {
            null => StatusKind.Unchecked,
            AppUpdateStatus.UpToDate => StatusKind.Applied,
            AppUpdateStatus.Available => StatusKind.UpdateAvailable,
            AppUpdateStatus.Unavailable => StatusKind.Offline,
            AppUpdateStatus.Rejected => StatusKind.Failed,
            _ => StatusKind.Prepared,
        },
    };

    public string PillText => State.Phase switch
    {
        AppUpdatePhase.Checking => Strings.AppUpdate_Checking,
        AppUpdatePhase.Downloading => Localized.Format(Strings.AppUpdate_Downloading, Available?.Version.Text ?? ""),
        AppUpdatePhase.Closing => Localized.Format(Strings.AppUpdate_Closing, Available?.Version.Text ?? ""),
        _ => State.Last?.Status switch
        {
            null => Strings.AppUpdate_NotChecked,
            AppUpdateStatus.UpToDate => Strings.AppUpdate_UpToDate,
            AppUpdateStatus.Available => Localized.Format(Strings.AppUpdate_Available, Available?.Version.Text ?? ""),
            AppUpdateStatus.Unavailable => Strings.AppUpdate_CouldNotCheck,
            AppUpdateStatus.Rejected => Strings.AppUpdate_Rejected,
            AppUpdateStatus.Withdrawn => Strings.AppUpdate_Withdrawn,
            _ => Strings.AppUpdate_NotConfigured,
        },
    };

    public string Detail
    {
        get
        {
            var installed = State.Installed.Text;
            if (State.Phase == AppUpdatePhase.Closing)
            {
                return Localized.Format(Strings.AppUpdate_ClosingDetail, Available?.Version.Text ?? "");
            }

            return State.Last switch
            {
                null => Localized.Format(Strings.AppUpdate_YouHave, installed),
                { Status: AppUpdateStatus.Available, Manifest: { } manifest } => Localized.Format(Strings.AppUpdate_ReleaseFacts, installed,
                    Formats.LongDate(manifest.Published), Formats.Size(manifest.Setup.Size)),
                { Status: AppUpdateStatus.UpToDate } check => Localized.Format(Strings.AppUpdate_CheckedAt, installed, Formats.LongDate(check.CheckedAt),
                    Formats.Time(check.CheckedAt)),
                { Status: AppUpdateStatus.Unavailable } check => check.Unavailable switch
                {
                    FeedUnavailableReason.NotPublished => Strings.AppUpdate_NotPublished,
                    FeedUnavailableReason.Refused => Strings.AppUpdate_Refused,
                    _ => Strings.AppUpdate_Unreachable,
                },
                { Status: AppUpdateStatus.Rejected } check => Localized.Format(Strings.AppUpdate_RejectedDetail, Rejection(check.Rejection)),
                { Status: AppUpdateStatus.Withdrawn } => Strings.AppUpdate_WithdrawnDetail,
                _ => Strings.AppUpdate_NotConfiguredDetail,
            };
        }
    }

    public string? Notes => Available?.NotesFor(CultureInfo.CurrentUICulture) is { Length: > 0 } notes ? notes : null;

    public bool HasNotes => Notes is not null;

    public string? Notice
    {
        get
        {
            if (Available is null || State.Phase != AppUpdatePhase.Idle)
            {
                return null;
            }

            return (State.Block ?? State.Stopped) switch
            {
                AppUpdateOutcome.GameOpen => Strings.AppUpdate_GameOpen,
                AppUpdateOutcome.GameOperationPending => Strings.AppUpdate_GameOperationPending,
                AppUpdateOutcome.Withdrawn => Strings.AppUpdate_WithdrawnDetail,
                AppUpdateOutcome.CorruptDownload => Strings.AppUpdate_CorruptDownload,
                _ => State.DownloadFailure is null ? null : Strings.AppUpdate_DownloadFailed,
            };
        }
    }

    public bool HasNotice => Notice is not null;

    public bool ShowsUpdate => Available is not null && State.Phase is AppUpdatePhase.Idle;

    public bool CanUpdate => ShowsUpdate && State.Block is null;

    public bool IsDownloading => State.Phase == AppUpdatePhase.Downloading;

    public double ProgressValue => Available is { } manifest && manifest.Setup.Size > 0 ? 100.0 * State.Received / manifest.Setup.Size : 0;

    public string ProgressText => Localized.Format(Strings.AppUpdate_Received, Formats.Size(State.Received), Formats.Size(Available?.Setup.Size ?? 0));

    public bool CanCheck => State.Phase == AppUpdatePhase.Idle && State.Last?.Status is not AppUpdateStatus.NotConfigured;

    public ICommand UpdateCommand => State.UpdateCommand;

    public ICommand CheckCommand => State.CheckNowCommand;

    public ICommand CancelCommand => State.CancelCommand;

    private static string Rejection(FeedRejection? rejection) => rejection switch
    {
        FeedRejection.UnknownKey => Strings.AppUpdate_RejectUnknownKey,
        FeedRejection.RevokedKey => Strings.AppUpdate_RejectRevokedKey,
        FeedRejection.BadSignature => Strings.AppUpdate_RejectBadSignature,
        FeedRejection.BadManifest => Strings.AppUpdate_RejectBadManifest,
        FeedRejection.RevocationNotByReserve => Strings.AppUpdate_RejectRevocation,
        FeedRejection.Expired => Strings.AppUpdate_RejectExpired,
        FeedRejection.OlderSequence => Strings.AppUpdate_RejectOlder,
        _ => Strings.AppUpdate_RejectMalformed,
    };

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var name in _derived)
        {
            OnPropertyChanged(name);
        }
    }
}
