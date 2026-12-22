namespace FrogLock.Infrastructure.Http;

internal sealed class NoConnection : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError, "Sin conexión: datos de ejemplo."));
}
