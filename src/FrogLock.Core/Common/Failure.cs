using System.ComponentModel;

namespace FrogLock.Core.Common;

public sealed record Failure(FailureCode Code)
{
    public string? Subject { get; init; }

    public string? Source { get; init; }

    public long? Number { get; init; }

    public long? Limit { get; init; }

    public DateTimeOffset? At { get; init; }

    public string? Detail { get; init; }

    public Failure? Cause { get; init; }

    public IReadOnlyList<Failure> Items { get; init; } = [];

    public bool Kept { get; init; }

    public bool Equals(Failure? other) =>
        other is not null && Code == other.Code && Subject == other.Subject && Source == other.Source && Number == other.Number
        && Limit == other.Limit && At == other.At && Detail == other.Detail && Kept == other.Kept && Equals(Cause, other.Cause)
        && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(Code, Subject, Source, Number, Limit, At, Detail, Items.Count);

    public static Failure Of(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is FailureException failed)
        {
            return failed.Failure;
        }

        var hresult = exception is Win32Exception win32 ? unchecked((int)0x80070000) | win32.NativeErrorCode : exception.HResult;
        var code = exception switch
        {
            UnauthorizedAccessException => FailureCode.AccessDenied,
            FileNotFoundException or DirectoryNotFoundException => FailureCode.NotFound,
            IOException or Win32Exception when hresult is SharingViolation or LockViolation => FailureCode.InUse,
            IOException { HResult: DiskFull or HandleDiskFull } => FailureCode.DiskFull,
            IOException => FailureCode.FileSystemError,
            _ => FailureCode.Unexpected,
        };
        return new Failure(code) { Detail = $"{exception.GetType().Name} 0x{hresult:X8}" };
    }

    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private const int HandleDiskFull = unchecked((int)0x80070027);
    private const int DiskFull = unchecked((int)0x80070070);
}

public class FailureException(Failure failure, Exception? innerException = null)
    : InvalidOperationException((failure ?? throw new ArgumentNullException(nameof(failure))).ToString(), innerException)
{
    public Failure Failure { get; } = failure;
}
