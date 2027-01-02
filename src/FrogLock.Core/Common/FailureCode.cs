namespace FrogLock.Core.Common;

public enum FailureCode
{
    Unexpected,

    Untranslated,

    NoWorkRegistered,

    OperationNotFound,

    OperationNotRetryable,

    AccessDenied,

    NotFound,

    InUse,

    DiskFull,

    FileSystemError,

    FileUnreadable,

    NotEnoughSpace,

    SizeMismatch,

    Md5Mismatch,

    CatalogUnavailable,

    DownloadsPermissionPending,

    DownloadsConsentRequired,

    DownloadsConsentDenied,

    ImagesPermissionPending,

    ImagesConsentRequired,

    ImagesConsentDenied,

    ImagesNeedIsolation,

    DownloadNotFound,

    DownloadCancelled,

    DownloadNotAllowed,

    DownloadProviderWait,

    DownloadGaveUp,

    DownloadFailed,

    DownloadNoSpace,

    DownloadMismatch,

    DownloadNotPausable,

    DownloadPauseWouldLose,

    DownloadCancelledNotResumable,

    DownloadTooLarge,

    DownloadChanged,

    HostWait,

    HostNotResponding,

    HostTimeout,

    HostUnreachable,

    HostConnectionCut,

    HostTls,

    HostForbidden,

    HostGone,

    HostError,

    HostNotADownload,

    HostTooMuch,

    HostRefused,

    AuthorOptOut,

    PackageNotImported,

    PackageNotInstalled,

    InspectionProblem,

    IsolationUnchecked,

    IsolationFailed,

    WorkerFailed,

    WorkerTimedOut,

    WorkerOutOfMemory,

    WorkerDidNotStart,

    WorkerLeftProcesses,

    WorkerNoReport,

    WorkerInvalidOutput,

    MediaWorkerFailed,

    StoreContentChanged,

    StoreContentMissing,

    EntryNameEmpty,

    EntryGone,

    SetGone,

    NoFilesChosen,

    FileNotInOffer,

    ReinstallMismatch,

    ApprovalRefused,

    UpdateEntryUnavailable,

    UpdateNotStaged,

    UpdateStillDownloading,

    UpdateNeedsApproval,

    UpdateSetGone,

    UpdateChoiceRequired,

    ApplyReviewLost,

    ApplyNoInstallation,

    ApplyStopped,

    ApplyInstallationChanged,

    ApplyUnavailable,

    ApplyPlanBlocked,

    ApplyReviewOutdated,

    ApplyInstallationBusy,

    ApplyUnfinishedOperation,

    ApplyGameNotClosed,

    ApplyNoSpace,

    ApplyRetiresForeign,

    ApplyPreparationFailed,

    ApplyNotAppliedUnknown,

    ApplyAbortedUnknown,

    MoveOutLost,

    MoveOutNoInstallation,

    MoveOutStopped,

    MoveOutUnavailable,

    MoveOutDestinationOccupied,

    MoveOutPreparationFailed,

    MoveOutInstallationBusy,

    MoveOutUnfinishedOperation,

    MoveOutGameNotClosed,

    MoveOutOutdated,

    MoveOutPlanBlocked,

    MoveOutAbortedUnknown,

    MoveOutUnknown,

    AutoexecNotAllowed,

    AutoexecInstallationBusy,

    AutoexecUnfinishedOperation,

    AutoexecUnreadable,

    AutoexecReadOnly,

    AutoexecChangedWhileSaving,

    AutoexecWriteFailed,

    ConVarsNotAllowed,

    ConVarsInstallationBusy,

    ConVarsUnfinishedOperation,

    ConVarsUnreadable,

    ConVarsReadOnly,

    ConVarsChangedWhileSaving,

    ConVarsWriteFailed,

    LaunchLost,

    LaunchNoInstallation,

    LaunchUnavailable,

    LaunchAwaitsRecovery,

    LaunchNotRetired,

    LaunchFailed,

    LaunchUnconfirmed,

    RemountReviewRequired,

    RemountUnavailable,

    RemountNotConfirmed,

    RemountLost,

    LibraryNewer,

    LibraryMigrationMismatch,

    LibraryBackupUnverified,

    LibrarySqliteTooOld,

    LibraryOnNetwork,

    LibraryDatabaseError,

    RecoveryJournalStillOpen,

    RecoveryGameInfoChangedOutside,

    RecoveryTreeMismatch,

    RecoveryFileChanged,

    GameInfoTooLarge,

    GameInfoTooDeep,

    GameInfoKeyWithoutValue,

    GameInfoBraceNotClosed,

    GameInfoBraceNotOpened,

    GameInfoBlockWithoutKey,

    GameInfoConditionWithoutEntry,

    GameInfoBlockInSearchPaths,

    GameInfoDuplicated,

    GameInfoSearchPathsMissing,

    GameInfoUnknownMarker,

    GameInfoQuoteNotClosed,

    GameInfoEscapedQuote,

    GameInfoAnchorMissing,

    GameInfoBlockNotBeforeAnchor,

    GameInfoAnchorGlued,

    GameInfoMarkerAlone,

    GameInfoMarkersUnpaired,

    GameInfoMarkerMisplaced,

    DownloadsNotAuthorized,

    OriginalsNotRemoved,

    SoundsConsentDenied,

    SoundsNeedIsolation,

    SoundMissing,

    SoundNotDownloaded,

    SoundNotSupported,

    SoundNotReadable,

    NoSoundOutput,

    VideosConsentDenied,
}
