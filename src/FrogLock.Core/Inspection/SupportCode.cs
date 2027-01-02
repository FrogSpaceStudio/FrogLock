using System.Globalization;
using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public static class SupportCode
{
    public const string NoCompleteSet = "VPK-50";

    public static string Of(ProblemKind kind) => string.Create(CultureInfo.InvariantCulture, $"{Family(kind)}-{(int)kind:D2}");

    public static IReadOnlyList<string> Of(Failure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Code switch
        {
            FailureCode.PackageNotImported or FailureCode.PackageNotInstalled when failure.Items.Count > 0 =>
                [.. failure.Items.Select(item => Of((ProblemKind)(item.Number ?? 0))).Distinct()],
            FailureCode.PackageNotImported or FailureCode.PackageNotInstalled
                when (InspectionVerdict)(failure.Number ?? 0) == InspectionVerdict.Completed => [NoCompleteSet],
            FailureCode.WorkerFailed when failure.Cause is { } cause && OfCause(cause.Code) is { } code => [code],
            _ => [],
        };
    }

    private static string Family(ProblemKind kind) => kind switch
    {
        ProblemKind.UnknownFormat or ProblemKind.CorruptArchive or ProblemKind.Encrypted or ProblemKind.NestingTooDeep
            or ProblemKind.MultiVolume or ProblemKind.DictionaryTooLarge or ProblemKind.Unsupported => "ARC",
        ProblemKind.CorruptVpk => "VPK",
        ProblemKind.InvalidName or ProblemKind.Traversal or ProblemKind.AbsolutePath or ProblemKind.UncPath or ProblemKind.ReservedName
            or ProblemKind.AlternateDataStream or ProblemKind.PathTooLong or ProblemKind.PathTooDeep or ProblemKind.Link or ProblemKind.Device
            or ProblemKind.Duplicate or ProblemKind.Collision => "NAME",
        ProblemKind.InputTooLarge or ProblemKind.ExpandedTooLarge or ProblemKind.TooManyEntries or ProblemKind.TooManyOutputs
            or ProblemKind.EntryRatio or ProblemKind.GlobalRatio or ProblemKind.ReportTooLarge => "SIZE",
        ProblemKind.RarArchive or ProblemKind.RarReaderMissing => "RAR",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string? OfCause(FailureCode cause) => cause switch
    {
        FailureCode.WorkerTimedOut => "WRK-01",
        FailureCode.WorkerOutOfMemory => "WRK-02",
        FailureCode.WorkerDidNotStart => "WRK-03",
        FailureCode.WorkerLeftProcesses => "WRK-04",
        FailureCode.WorkerNoReport => "WRK-05",
        FailureCode.WorkerInvalidOutput => "WRK-06",
        FailureCode.StoreContentChanged => "WRK-07",
        FailureCode.StoreContentMissing => "WRK-08",
        _ => null,
    };
}
