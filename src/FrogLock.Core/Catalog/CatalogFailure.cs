using FrogLock.Core.Common;

namespace FrogLock.Core.Catalog;

public enum CatalogFailureKind
{
    PermissionPending,

    ConsentRequired,

    ConsentDenied,

    Offline,

    Limited,

    InvalidResponse,

    NotFound,

    Retired,

    FileWithdrawn,
}

public sealed record CatalogFailure(CatalogFailureKind Kind, string Detail = "", DateTimeOffset? RetryAt = null)
{
    public static CatalogFailure ConsentDenied { get; } = new(CatalogFailureKind.ConsentDenied, "SET-011: GameBananaCatalog denegado.");

    public Failure AsFailure() => new(FailureCode.CatalogUnavailable) { Number = (long)Kind, At = RetryAt, Detail = Detail };
}

public sealed class CatalogUnavailableException : Exception
{
    public CatalogUnavailableException(CatalogFailure failure, Exception? innerException = null)
        : base($"{(failure ?? throw new ArgumentNullException(nameof(failure))).Kind}: {failure.Detail}", innerException)
    {
        Failure = failure;
    }

    public CatalogFailure Failure { get; }
}
