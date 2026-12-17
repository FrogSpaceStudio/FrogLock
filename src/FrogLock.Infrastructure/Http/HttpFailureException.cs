using System.Net;

namespace FrogLock.Infrastructure.Http;

internal enum HttpFailure
{
    Refused,

    TooLarge,

    Timeout,

    Network,

    Tls,

    Status,

    Deferred,
}

internal sealed class HttpFailureException(HttpFailure failure, string host, string message, Exception? innerException = null,
    HttpStatusCode? statusCode = null, DateTimeOffset? retryAt = null, string? mediaType = null)
    : Exception(message, innerException)
{
    public string? MediaType { get; } = mediaType;

    public HttpFailure Failure { get; } = failure;

    public string Host { get; } = host;

    public HttpStatusCode? StatusCode { get; } = statusCode;

    public DateTimeOffset? RetryAt { get; } = retryAt;
}
