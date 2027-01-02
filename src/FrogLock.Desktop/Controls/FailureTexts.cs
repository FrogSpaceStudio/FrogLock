using System.Globalization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ConVars;
using FrogLock.Core.Inspection;
using FrogLock.Core.Installations;
using FrogLock.Core.Profiles;
using FrogLock.Core.Store;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Controls;

public static class FailureTexts
{
    public static string Of(Exception exception) => exception switch
    {
        EntryNotChoosableException choice => choice.Reason switch
        {
            ChoiceBlock.NoInstallation => Strings.Library_WithoutAnInstallationTheLibrary,
            ChoiceBlock.NotInLibrary => Strings.Choice_NotInLibrary,
            ChoiceBlock.WaitingForSelection => Strings.Choice_WaitingForSelection,
            _ => Strings.Choice_ReviewRequired,
        },
        CatalogUnavailableException catalog => Catalog(catalog.Failure),
        ProfileNameException { Problem: ProfileNameProblem.Empty } => Strings.Profile_NameEmpty,
        ProfileNameException { Problem: ProfileNameProblem.TooLong } => Localized.Format(Strings.Profile_NameTooLong, Profile.MaxNameLength),
        ProfileNameException taken => Localized.Format(Strings.Profile_NameTaken, taken.Name),
        ProfileNotFoundException => Strings.Profile_NotFound,
        ProfileDeletionRefusedException { Reason: ProfileDeletionBlock.OnlyProfile } => Strings.Profile_OnlyProfile,
        ProfileDeletionRefusedException refused => Localized.Format(Strings.Profile_ChosenWithoutSuccessor, refused.ProfileName),
        _ => Of(FailureOf(exception)),
    };

    public static string Cause(Exception exception) => Cause(FailureOf(exception));

    public static Failure FailureOf(Exception exception) => exception switch
    {
        NotEnoughSpaceException space => space.Failure,
        ContentMismatchException mismatch => mismatch.Failure,
        CatalogUnavailableException catalog => catalog.Failure.AsFailure(),
        _ => Failure.Of(exception),
    };

    public static string Of(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return Sentence(failure) ?? Capitalized(Cause(failure));
    }

    public static string Brief(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Code switch
        {
            FailureCode.PackageNotImported => Localized.Format(Strings.Package_NotImported, failure.Subject, WhyNotImported(failure)),
            FailureCode.PackageNotInstalled => Localized.Format(Strings.Package_NotInstalled, failure.Subject, WhyNotImported(failure)),
            FailureCode.WorkerFailed => Localized.Format(Strings.Failure_WorkerFailed, CauseOf(failure)),
            _ => Of(failure),
        };
    }

    public static string? Advice(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (!FailureReport.Covers(failure))
        {
            return null;
        }

        var step = NextStep(failure);
        return failure.Code == FailureCode.WorkerFailed ? $"{step} {Strings.Advice_CopyIfRepeats}"
            : step is null ? $"{Strings.Advice_NotInstallable} {Strings.Advice_CopyIfMistake} {Strings.Advice_ReportKept}"
            : $"{step} {Strings.Advice_ReportKept}";
    }

    public static string Cause(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return Fragment(failure) ?? Sentence(failure)!;
    }

    public static string Catalog(CatalogFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return Catalog(failure.Kind, failure.RetryAt);
    }

    public static string Problem(ProblemKind kind) => kind switch
    {
        ProblemKind.UnknownFormat => Strings.Problem_UnknownFormat,
        ProblemKind.CorruptArchive => Strings.Problem_CorruptArchive,
        ProblemKind.CorruptVpk => Strings.Problem_CorruptVpk,
        ProblemKind.InvalidName => Strings.Problem_InvalidName,
        ProblemKind.Traversal => Strings.Problem_Traversal,
        ProblemKind.AbsolutePath => Strings.Problem_AbsolutePath,
        ProblemKind.UncPath => Strings.Problem_UncPath,
        ProblemKind.ReservedName => Strings.Problem_ReservedName,
        ProblemKind.AlternateDataStream => Strings.Problem_AlternateDataStream,
        ProblemKind.PathTooLong => Strings.Problem_PathTooLong,
        ProblemKind.PathTooDeep => Strings.Problem_PathTooDeep,
        ProblemKind.Link => Strings.Problem_Link,
        ProblemKind.Device => Strings.Problem_Device,
        ProblemKind.Duplicate => Strings.Problem_Duplicate,
        ProblemKind.Collision => Strings.Problem_Collision,
        ProblemKind.Encrypted => Strings.Problem_Encrypted,
        ProblemKind.NestingTooDeep => Strings.Problem_NestingTooDeep,
        ProblemKind.InputTooLarge => Strings.Problem_InputTooLarge,
        ProblemKind.ExpandedTooLarge => Strings.Problem_ExpandedTooLarge,
        ProblemKind.TooManyEntries => Strings.Problem_TooManyEntries,
        ProblemKind.TooManyOutputs => Strings.Problem_TooManyOutputs,
        ProblemKind.EntryRatio => Strings.Problem_EntryRatio,
        ProblemKind.GlobalRatio => Strings.Problem_GlobalRatio,
        ProblemKind.ReportTooLarge => Strings.Problem_ReportTooLarge,
        ProblemKind.MultiVolume => Strings.Problem_MultiVolume,
        ProblemKind.DictionaryTooLarge => Strings.Problem_DictionaryTooLarge,
        ProblemKind.Unsupported => Strings.Problem_Unsupported,
        ProblemKind.RarArchive => Strings.Problem_RarArchive,
        ProblemKind.RarReaderMissing => Strings.Problem_RarReaderMissing,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string Isolation(IsolationCheck check) => check switch
    {
        IsolationCheck.WorkerLaunched => Strings.Isolation_WorkerLaunched,
        IsolationCheck.LimitsVerified => Strings.Isolation_LimitsVerified,
        IsolationCheck.OutputAgreed => Strings.Isolation_OutputAgreed,
        IsolationCheck.InputRead => Strings.Isolation_InputRead,
        IsolationCheck.ProbesAttempted => Strings.Isolation_ProbesAttempted,
        IsolationCheck.ProbesBlocked => Strings.Isolation_ProbesBlocked,
        IsolationCheck.ProbesDenied => Strings.Isolation_ProbesDenied,
        IsolationCheck.MemoryLimitEnforced => Strings.Isolation_MemoryLimitEnforced,
        _ => throw new ArgumentOutOfRangeException(nameof(check), check, null),
    };

    public static string Stopped(StopReason reason, string detail) => reason switch
    {
        StopReason.CancelRequested => Strings.Stop_CancelRequested,
        StopReason.GameStarted => Localized.Format(Strings.Stop_GameStarted, detail),
        StopReason.StepFailed => Localized.Format(Strings.Stop_StepFailed, detail),
        StopReason.GameInfoChangedOutside => Localized.Format(Strings.Stop_GameInfoChangedOutside, detail),
        StopReason.VerificationFailed => Localized.Format(Strings.Stop_VerificationFailed, detail),
        StopReason.FinishAfterCommitFailed => Localized.Format(Strings.Stop_FinishAfterCommitFailed, detail),
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private static string Catalog(CatalogFailureKind kind, DateTimeOffset? retryAt) => kind switch
    {
        CatalogFailureKind.PermissionPending => Strings.Catalog_PermissionPending,
        CatalogFailureKind.ConsentRequired => Strings.Catalog_ConsentRequired,
        CatalogFailureKind.ConsentDenied => Strings.Catalog_ConsentDenied,
        CatalogFailureKind.Offline => Strings.Catalog_Offline,
        CatalogFailureKind.Limited when retryAt is { } at => Localized.Format(Strings.Catalog_LimitedUntil, Formats.Time(at)),
        CatalogFailureKind.Limited => Strings.Catalog_Limited,
        CatalogFailureKind.NotFound => Strings.Catalog_NotFound,
        CatalogFailureKind.Retired => Strings.Catalog_Retired,
        CatalogFailureKind.FileWithdrawn => Strings.Catalog_FileWithdrawn,
        _ => Strings.Catalog_InvalidResponse,
    };

    private static string? Sentence(Failure failure) => failure.Code switch
    {
        FailureCode.Untranslated => Localized.Format(Strings.Failure_Untranslated, failure.Detail),
        FailureCode.NoWorkRegistered => Localized.Format(Strings.Failure_NoWorkRegistered, failure.Subject),
        FailureCode.OperationNotFound => Strings.Failure_OperationNotFound,
        FailureCode.OperationNotRetryable => Strings.Failure_OperationNotRetryable,
        FailureCode.FileUnreadable => Localized.Format(Strings.Startup_CouldNotReadYourFile, failure.Subject, CauseOf(failure)),
        FailureCode.NotEnoughSpace => Localized.Format(Strings.Failure_NotEnoughSpace, failure.Subject, Formats.Size(failure.Number ?? 0)),
        FailureCode.CatalogUnavailable => Catalog((CatalogFailureKind)(failure.Number ?? 0), failure.At),
        FailureCode.DownloadsPermissionPending => Strings.Startup_GameBananaDownloadsAreWaitingFor,
        FailureCode.DownloadsNotAuthorized => Strings.Startup_GameBananaDownloadsAreNotAuthorized,
        FailureCode.DownloadsConsentRequired => Strings.Startup_BeforeDownloadingDecideWhetherYou,
        FailureCode.DownloadsConsentDenied => Strings.Startup_YouDidNotAllowDownloads,
        FailureCode.ImagesPermissionPending => Strings.Startup_GameBananaImagesAreWaitingFor,
        FailureCode.ImagesConsentRequired => Strings.Startup_GameBananaImagesAreNotShown,
        FailureCode.ImagesConsentDenied => Strings.Startup_YouDidNotAllowRequesting,
        FailureCode.ImagesNeedIsolation => Strings.Failure_ImagesNeedIsolation,
        FailureCode.SoundsConsentDenied => Strings.Failure_SoundsConsentDenied,
        FailureCode.VideosConsentDenied => Strings.Failure_VideosConsentDenied,
        FailureCode.SoundsNeedIsolation => Strings.Failure_SoundsNeedIsolation,
        FailureCode.SoundMissing => Strings.Failure_SoundMissing,
        FailureCode.SoundNotDownloaded => Strings.Failure_SoundNotDownloaded,
        FailureCode.SoundNotSupported => Strings.Failure_SoundNotSupported,
        FailureCode.SoundNotReadable => Strings.Failure_SoundNotReadable,
        FailureCode.NoSoundOutput => Strings.Failure_NoSoundOutput,
        FailureCode.DownloadNotFound => Strings.Failure_DownloadNotFound,
        FailureCode.DownloadCancelled => Localized.Format(Strings.Failure_DownloadCancelled, failure.Subject),
        FailureCode.DownloadNotAllowed => Localized.Format(Strings.Failure_DownloadNotAllowed, failure.Subject, CauseSentence(failure)),
        FailureCode.DownloadProviderWait => Localized.Format(Strings.Failure_DownloadProviderWait, failure.Subject, failure.Source,
            failure.At is { } at ? Formats.Time(at) : "", Kept(failure)),
        FailureCode.DownloadGaveUp => Localized.Format(Strings.Failure_DownloadGaveUp, failure.Subject, failure.Number, CauseSentence(failure), Kept(failure)),
        FailureCode.DownloadFailed => Localized.Format(Strings.Failure_DownloadFailed, failure.Subject, CauseSentence(failure), Kept(failure)),
        FailureCode.DownloadNoSpace => Localized.Format(Strings.Failure_DownloadNoSpace, failure.Subject, Formats.Size(failure.Number ?? 0), Kept(failure)),
        FailureCode.DownloadMismatch => Localized.Format(Strings.Failure_DownloadMismatch, failure.Subject, failure.Source, CauseOf(failure)),
        FailureCode.DownloadNotPausable => Strings.Failure_DownloadNotPausable,
        FailureCode.DownloadPauseWouldLose => Strings.Failure_DownloadPauseWouldLose,
        FailureCode.DownloadCancelledNotResumable => Strings.Failure_DownloadCancelledNotResumable,
        FailureCode.AuthorOptOut => Localized.Format(Strings.Failure_AuthorOptOut, failure.Subject, failure.Detail, failure.Source),
        FailureCode.PackageNotImported or FailureCode.PackageNotInstalled => Whole(failure),
        FailureCode.IsolationUnchecked => Strings.Isolation_ImportOffUnchecked,
        FailureCode.IsolationFailed => Localized.Format(Strings.Isolation_ImportOffFailed, failure.Subject,
            failure.At is { } checkedAt ? Formats.LongDate(checkedAt) : "", failure.At is { } time ? Formats.Time(time) : "", IsolationOf(failure)),
        FailureCode.WorkerFailed => Whole(failure),
        FailureCode.EntryNameEmpty => Strings.Failure_EntryNameEmpty,
        FailureCode.EntryGone => Strings.Failure_EntryGone,
        FailureCode.SetGone => Strings.Failure_SetGone,
        FailureCode.NoFilesChosen => Strings.Failure_NoFilesChosen,
        FailureCode.FileNotInOffer => Localized.Format(Strings.Failure_FileNotInOffer, failure.Subject),
        FailureCode.OriginalsNotRemoved => Strings.Failure_OriginalsNotRemoved,
        FailureCode.ReinstallMismatch => Localized.Format(Strings.Failure_ReinstallMismatch, failure.Subject),
        FailureCode.ApprovalRefused => Localized.Format((InspectionVerdict)(failure.Number ?? 0) == InspectionVerdict.Incomplete
            ? Strings.Failure_ApprovalRefusedIncomplete : Strings.Failure_ApprovalRefusedRejected, failure.Limit, failure.Subject),
        FailureCode.UpdateEntryUnavailable => Strings.Failure_UpdateEntryUnavailable,
        FailureCode.UpdateNotStaged => Localized.Format(Strings.Failure_UpdateNotStaged, failure.Subject),
        FailureCode.UpdateStillDownloading => Localized.Format(Strings.Failure_UpdateStillDownloading, failure.Subject),
        FailureCode.UpdateNeedsApproval => Localized.Format(failure.Number == 1 ? Strings.Failure_UpdateNeedsApprovalOne : Strings.Failure_UpdateNeedsApprovalMany,
            failure.Detail),
        FailureCode.UpdateSetGone => Strings.Failure_UpdateSetGone,
        FailureCode.UpdateChoiceRequired => Localized.Format(Strings.Failure_UpdateChoiceRequired, failure.Subject, failure.Number),
        FailureCode.ApplyReviewLost => Strings.PlanReview_NotAppliedTheReviewedPlan,
        FailureCode.ApplyNoInstallation => Strings.PlanReview_NotAppliedThereIsNo,
        FailureCode.ApplyStopped => Localized.Format(Strings.PlanReview_TheOperationStoppedHalfwayThe, StoppedOf(failure)),
        FailureCode.ApplyInstallationChanged => Strings.PlanReview_NotAppliedThePlanWas,
        FailureCode.ApplyUnavailable => Localized.Format(Strings.PlanReview_NotApplied, CapabilityOf(failure)),
        FailureCode.ApplyPlanBlocked => Strings.PlanReview_NotAppliedThePlanHas,
        FailureCode.ApplyReviewOutdated => Strings.PlanReview_NotAppliedSomethingChangedSince,
        FailureCode.ApplyInstallationBusy => Strings.PlanReview_NotAppliedAnotherFrogLockInstance,
        FailureCode.ApplyUnfinishedOperation => Strings.PlanReview_NotAppliedThereIsA,
        FailureCode.ApplyGameNotClosed => (GameRunState)(failure.Number ?? 0) switch
        {
            GameRunState.Unknown => Strings.PlanReview_NotAppliedWeCannotTell,
            GameRunState.SteamUpdating => Strings.PlanReview_NotAppliedSteamIsUpdating,
            _ => Strings.PlanReview_NotAppliedDeadlockIsOpen,
        },
        FailureCode.ApplyNoSpace => Localized.Format(Strings.PlanReview_NotAppliedTheGameDisk, Formats.Size(failure.Number ?? 0)),
        FailureCode.ApplyRetiresForeign => Localized.Format(Strings.PlanReview_NotAppliedThePlanWould, failure.Number),
        FailureCode.ApplyPreparationFailed => Localized.Format(Strings.PlanReview_NotAppliedPreparationFailedThe, CauseOf(failure)),
        FailureCode.ApplyNotAppliedUnknown => Strings.PlanReview_NotAppliedForAnUnknown,
        FailureCode.ApplyAbortedUnknown => Strings.PlanReview_NotAppliedTheGameDid,
        FailureCode.MoveOutLost => Strings.Tools_NothingWasMovedFrogLockClosed,
        FailureCode.MoveOutNoInstallation => Strings.Tools_NothingWasMovedTheSelected,
        FailureCode.MoveOutStopped => Localized.Format(Strings.Tools_StoppedHalfwayTheJournalKeeps, StoppedOf(failure), failure.Subject),
        FailureCode.MoveOutUnavailable => Localized.Format(Strings.Tools_NothingWasMoved, CapabilityOf(failure)),
        FailureCode.MoveOutDestinationOccupied => Localized.Format(Strings.Tools_NothingWasMovedAlreadyExists, failure.Subject, Copies(failure)),
        FailureCode.MoveOutPreparationFailed => Localized.Format(Strings.Tools_NothingWasMovedTheGame, CauseOf(failure), Copies(failure)),
        FailureCode.MoveOutInstallationBusy => Localized.Format(Strings.Tools_NothingWasMovedAnotherFrogLock, Copies(failure)),
        FailureCode.MoveOutUnfinishedOperation => Localized.Format(Strings.Tools_NothingWasMovedThereIs, Copies(failure)),
        FailureCode.MoveOutGameNotClosed => Localized.Format((GameRunState)(failure.Number ?? 0) == GameRunState.Unknown
            ? Strings.Tools_NothingWasMovedWeCannot : Strings.Tools_NothingWasMovedDeadlockIs, Copies(failure)),
        FailureCode.MoveOutOutdated => Localized.Format(Strings.Tools_NothingWasMovedSomethingChanged, Copies(failure)),
        FailureCode.MoveOutPlanBlocked => Strings.Tools_NothingWasMovedGameinfogiCannot,
        FailureCode.MoveOutAbortedUnknown => Localized.Format(Strings.Tools_NothingWasMovedTheGameDid, Copies(failure)),
        FailureCode.MoveOutUnknown => Strings.Tools_NothingWasMovedForAn,
        FailureCode.AutoexecNotAllowed or FailureCode.ConVarsNotAllowed => (CapabilityReason)(failure.Number ?? 0) switch
        {
            CapabilityReason.None or CapabilityReason.ConfigPending or CapabilityReason.SteamLibrariesUnknown =>
                failure.Code == FailureCode.ConVarsNotAllowed ? Strings.Failure_ConVarsNotAllowed : Strings.Failure_AutoexecNotAllowed,
            var reason => CapabilityTexts.ConfigReason(reason) ?? CapabilityOf(failure),
        },
        FailureCode.AutoexecInstallationBusy or FailureCode.ConVarsInstallationBusy => Strings.Failure_AutoexecInstallationBusy,
        FailureCode.AutoexecUnfinishedOperation or FailureCode.ConVarsUnfinishedOperation => Strings.Failure_AutoexecUnfinishedOperation,
        FailureCode.AutoexecUnreadable => Strings.Failure_AutoexecUnreadable,
        FailureCode.AutoexecReadOnly => Strings.Failure_AutoexecReadOnly,
        FailureCode.AutoexecChangedWhileSaving => Strings.Failure_AutoexecChangedWhileSaving,
        FailureCode.AutoexecWriteFailed => Localized.Format(Strings.Failure_AutoexecWriteFailed, CauseSentence(failure)),
        FailureCode.ConVarsUnreadable => (ConVarsRejection)(failure.Number ?? 0) switch
        {
            ConVarsRejection.Missing => Strings.Failure_ConVarsMissing,
            ConVarsRejection.Link => Strings.Capability_GameInfoNotRegularFile,
            _ => Strings.Failure_ConVarsUnreadable,
        },
        FailureCode.ConVarsReadOnly => Strings.Failure_ConVarsReadOnly,
        FailureCode.ConVarsChangedWhileSaving => Strings.Failure_ConVarsChangedWhileSaving,
        FailureCode.ConVarsWriteFailed => Localized.Format(Strings.Failure_ConVarsWriteFailed, CauseSentence(failure)),
        FailureCode.LaunchLost => Strings.Launch_NotLaunchedFrogLockClosed,
        FailureCode.LaunchNoInstallation => Strings.Launch_NotLaunchedNoInstallation,
        FailureCode.LaunchUnavailable => Localized.Format(Strings.Launch_NotLaunched, LaunchCapabilityOf(failure)),
        FailureCode.LaunchAwaitsRecovery => Strings.Launch_NotLaunchedAwaitsRecovery,
        FailureCode.LaunchNotRetired => Localized.Format(Strings.Launch_NotLaunchedNotRemoved, CauseSentence(failure)),
        FailureCode.LaunchFailed => Localized.Format(Strings.Launch_NotLaunchedSteam, failure.Detail ?? ""),
        FailureCode.LaunchUnconfirmed => Strings.Launch_Unconfirmed,
        FailureCode.RemountReviewRequired => Strings.Launch_NotRestoredReview,
        FailureCode.RemountUnavailable => Localized.Format(Strings.Launch_NotRestored, CapabilityOf(failure)),
        FailureCode.RemountNotConfirmed => Localized.Format(Strings.Launch_NotRestored, CauseSentence(failure)),
        FailureCode.RemountLost => Strings.Launch_NotRestoredFrogLockClosed,
        FailureCode.LibraryNewer => Localized.Format(Strings.Failure_LibraryNewer, failure.Number, failure.Limit),
        FailureCode.LibraryMigrationMismatch => Localized.Format(Strings.Failure_LibraryMigrationMismatch, failure.Number),
        FailureCode.LibraryBackupUnverified => Localized.Format(Strings.Failure_LibraryBackupUnverified, failure.Detail, failure.Number, failure.Limit),
        FailureCode.LibrarySqliteTooOld => Localized.Format(Strings.Failure_LibrarySqliteTooOld, failure.Subject, failure.Detail),
        FailureCode.LibraryOnNetwork => Localized.Format(Strings.Failure_LibraryOnNetwork, failure.Subject),
        _ => null,
    };

    private static string? Fragment(Failure failure) => failure.Code switch
    {
        FailureCode.Unexpected => Localized.Format(Strings.Failure_Unexpected, failure.Detail),
        FailureCode.AccessDenied => Localized.Format(Strings.Failure_AccessDenied, failure.Detail),
        FailureCode.NotFound => Localized.Format(Strings.Failure_NotFound, failure.Detail),
        FailureCode.InUse => Localized.Format(Strings.Failure_InUse, failure.Detail),
        FailureCode.DiskFull => Localized.Format(Strings.Failure_DiskFull, failure.Detail),
        FailureCode.FileSystemError => Localized.Format(Strings.Failure_FileSystemError, failure.Detail),
        FailureCode.SizeMismatch => Localized.Format(Strings.Failure_SizeMismatch, failure.Number, failure.Limit),
        FailureCode.Md5Mismatch => Localized.Format(Strings.Failure_Md5Mismatch, failure.Subject, failure.Detail),
        FailureCode.DownloadTooLarge => Localized.Format(Strings.Failure_DownloadTooLarge, Formats.Size(failure.Number ?? 0), Formats.Size(failure.Limit ?? 0)),
        FailureCode.DownloadChanged => Localized.Format(Strings.Failure_DownloadChanged, failure.Source),
        FailureCode.HostWait => Localized.Format(Strings.Failure_HostWait, failure.Source),
        FailureCode.HostNotResponding => Localized.Format(Strings.Failure_HostNotResponding, failure.Source, failure.Number),
        FailureCode.HostTimeout => Localized.Format(Strings.Failure_HostTimeout, failure.Source),
        FailureCode.HostUnreachable => Localized.Format(Strings.Failure_HostUnreachable, failure.Source),
        FailureCode.HostConnectionCut => Localized.Format(Strings.Failure_HostConnectionCut, failure.Source),
        FailureCode.HostTls => Localized.Format(Strings.Failure_HostTls, failure.Source),
        FailureCode.HostForbidden => Localized.Format(Strings.Failure_HostForbidden, failure.Source),
        FailureCode.HostGone => Localized.Format(Strings.Failure_HostGone, failure.Source, failure.Number),
        FailureCode.HostError => Localized.Format(Strings.Failure_HostError, failure.Source, failure.Number),
        FailureCode.HostNotADownload => Localized.Format(Strings.Failure_HostNotADownload, failure.Source, failure.Number),
        FailureCode.HostTooMuch => Localized.Format(Strings.Failure_HostTooMuch, failure.Source),
        FailureCode.HostRefused => Localized.Format(Strings.Failure_HostRefused, failure.Source),
        FailureCode.InspectionProblem => ProblemOf(failure),
        FailureCode.WorkerTimedOut => Strings.Failure_WorkerTimedOut,
        FailureCode.WorkerOutOfMemory => Strings.Failure_WorkerOutOfMemory,
        FailureCode.WorkerDidNotStart => Localized.Format(Strings.Failure_WorkerDidNotStart, failure.Detail),
        FailureCode.WorkerLeftProcesses => Localized.Format(Strings.Failure_WorkerLeftProcesses, failure.Number),
        FailureCode.WorkerNoReport => Localized.Format(Strings.Failure_WorkerNoReport, failure.Detail),
        FailureCode.WorkerInvalidOutput => Localized.Format(Strings.Failure_WorkerInvalidOutput, failure.Detail),
        FailureCode.MediaWorkerFailed => Localized.Format(Strings.Failure_MediaWorkerFailed, failure.Detail),
        FailureCode.StoreContentChanged => Localized.Format(Strings.Failure_StoreContentChanged, failure.Subject),
        FailureCode.StoreContentMissing => Localized.Format(Strings.Failure_StoreContentMissing, failure.Subject),
        FailureCode.RecoveryJournalStillOpen => Localized.Format(Strings.Failure_RecoveryJournalStillOpen, failure.Detail),
        FailureCode.RecoveryGameInfoChangedOutside => Strings.Failure_RecoveryGameInfoChangedOutside,
        FailureCode.RecoveryTreeMismatch => Strings.Failure_RecoveryTreeMismatch,
        FailureCode.RecoveryFileChanged => Localized.Format(Strings.Failure_RecoveryFileChanged, failure.Subject),
        FailureCode.LibraryDatabaseError => Localized.Format(Strings.Failure_LibraryDatabaseError, failure.Detail),
        _ => GameInfo(failure),
    };

    private static string? GameInfo(Failure failure)
    {
        var problem = failure.Code switch
        {
            FailureCode.GameInfoTooLarge => Localized.Format(Strings.GameInfo_TooLarge, Formats.Size(failure.Limit ?? 0)),
            FailureCode.GameInfoTooDeep => Localized.Format(Strings.GameInfo_TooDeep, failure.Limit),
            FailureCode.GameInfoKeyWithoutValue => Strings.GameInfo_KeyWithoutValue,
            FailureCode.GameInfoBraceNotClosed => Strings.GameInfo_BraceNotClosed,
            FailureCode.GameInfoBraceNotOpened => Strings.GameInfo_BraceNotOpened,
            FailureCode.GameInfoBlockWithoutKey => Strings.GameInfo_BlockWithoutKey,
            FailureCode.GameInfoConditionWithoutEntry => Strings.GameInfo_ConditionWithoutEntry,
            FailureCode.GameInfoBlockInSearchPaths => Strings.GameInfo_BlockInSearchPaths,
            FailureCode.GameInfoDuplicated => Localized.Format(Strings.GameInfo_Duplicated, failure.Subject),
            FailureCode.GameInfoSearchPathsMissing => Strings.GameInfo_SearchPathsMissing,
            FailureCode.GameInfoUnknownMarker => Localized.Format(Strings.GameInfo_UnknownMarker, failure.Subject),
            FailureCode.GameInfoQuoteNotClosed => Strings.GameInfo_QuoteNotClosed,
            FailureCode.GameInfoEscapedQuote => Strings.GameInfo_EscapedQuote,
            FailureCode.GameInfoAnchorMissing => Strings.GameInfo_AnchorMissing,
            FailureCode.GameInfoBlockNotBeforeAnchor => Strings.GameInfo_BlockNotBeforeAnchor,
            FailureCode.GameInfoAnchorGlued => Strings.GameInfo_AnchorGlued,
            FailureCode.GameInfoMarkerAlone => Strings.GameInfo_MarkerAlone,
            FailureCode.GameInfoMarkersUnpaired => Strings.GameInfo_MarkersUnpaired,
            FailureCode.GameInfoMarkerMisplaced => Strings.GameInfo_MarkerMisplaced,
            _ => null,
        };
        return problem is not null && failure.Number is { } line ? Localized.Format(Strings.GameInfo_AtLine, line, problem) : problem;
    }

    private static string CauseOf(Failure failure) => failure.Cause is { } cause ? Cause(cause) : Strings.Activity_FailedWithNoRecordedReason;

    private static string CauseSentence(Failure failure) => failure.Cause is { } cause ? Of(cause) : Strings.Activity_FailedWithNoRecordedReason;

    private static string Kept(Failure failure) => failure.Kept ? Strings.Failure_DownloadKept : Strings.Failure_DownloadNothingKept;

    private static string Copies(Failure failure) => failure.Source is { } destination ? Localized.Format(Strings.Tools_TheCopiesAlreadyMadeAre, destination) : "";

    private static string StoppedOf(Failure failure) => Stopped((StopReason)(failure.Number ?? 0), failure.Detail ?? "");

    private static string CapabilityOf(Failure failure) =>
        CapabilityTexts.Reason((CapabilityReason)(failure.Number ?? 0), failure.Detail ?? "", failure.Cause);

    private static string LaunchCapabilityOf(Failure failure) => CapabilityTexts.Reason(new Capability(failure.Subject ?? InstallationCapabilities.LaunchKey,
        CapabilityState.TemporarilyBlocked, (CapabilityReason)(failure.Number ?? 0), "", DateTimeOffset.MinValue) { Detail = failure.Detail ?? "", Cause = failure.Cause });

    private static string ProblemOf(Failure failure) => string.IsNullOrEmpty(failure.Detail)
        ? Problem((ProblemKind)(failure.Number ?? 0))
        : $"{Problem((ProblemKind)(failure.Number ?? 0))} ({failure.Detail})";

    public static string Isolation(IsolationCheck check, string? detail) =>
        string.IsNullOrEmpty(detail) ? Isolation(check) : $"{Isolation(check)} ({detail})";

    private static string IsolationOf(Failure failure) => Isolation((IsolationCheck)(failure.Number ?? 0), failure.Detail);

    private static string Whole(Failure failure)
    {
        var parts = new List<string> { Brief(failure) };
        if (NextStep(failure) is { } step)
        {
            parts.Add(step);
        }

        if (SupportCode.Of(failure) is { Count: > 0 } codes)
        {
            parts.Add(Localized.Format(Strings.Failure_CodeLine, string.Join(" · ", codes)));
        }

        return string.Join(" ", parts);
    }

    private static string? NextStep(Failure failure) => failure.Code == FailureCode.WorkerFailed
        ? Strings.Advice_WorkerRetry
        : failure.Items.Count == 0 ? null
        : (ProblemKind)(failure.Items[0].Number ?? 0) switch
        {
            ProblemKind.RarArchive or ProblemKind.UnknownFormat or ProblemKind.Encrypted or ProblemKind.NestingTooDeep or ProblemKind.MultiVolume
                or ProblemKind.DictionaryTooLarge or ProblemKind.Unsupported => Strings.Advice_Repack,
            ProblemKind.RarReaderMissing => Strings.Advice_UpdateWindows,
            ProblemKind.CorruptArchive or ProblemKind.CorruptVpk =>
                failure.Code == FailureCode.PackageNotInstalled ? Strings.Advice_DownloadAgain : Strings.Advice_ChooseAnother,
            _ => null,
        };

    private static string WhyNotImported(Failure failure)
    {
        var first = failure.Items.Count > 0 ? Problem((ProblemKind)(failure.Items[0].Number ?? 0)) : "";
        var more = (failure.Limit ?? failure.Items.Count) - 1;
        var reason = more > 0 ? Localized.Format(Strings.Package_AndMoreReasons, first, more) : first;
        return (InspectionVerdict)(failure.Number ?? 0) switch
        {
            InspectionVerdict.Rejected => reason,
            InspectionVerdict.Incomplete => Localized.Format(Strings.Package_StoppedBecause, reason),
            _ => Strings.Package_NoCompleteVpkSet,
        };
    }

    private static string Capitalized(string fragment) =>
        fragment.Length > 0 && char.IsLower(fragment[0])
            ? string.Concat(fragment[..1].ToUpper(CultureInfo.CurrentCulture), fragment[1..], ".")
            : string.Concat(fragment, ".");
}
