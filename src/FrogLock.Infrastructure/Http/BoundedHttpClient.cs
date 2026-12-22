using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Http;

internal sealed partial class BoundedHttpClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly HostAllowlist _hosts;
    private readonly RequestBudget _budget;
    private readonly HttpLimits _limits;
    private readonly RetryPolicy _retry;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public BoundedHttpClient(HostAllowlist hosts, RequestBudget budget, UserAgent userAgent, HttpLimits limits, RetryPolicy retry,
        TimeProvider time, ILogger<BoundedHttpClient> logger)
        : this(hosts, budget, userAgent, limits, retry, time, logger, CreateTransport(limits))
    {
    }

    internal BoundedHttpClient(HostAllowlist hosts, RequestBudget budget, UserAgent userAgent, HttpLimits limits, RetryPolicy retry,
        TimeProvider time, ILogger<BoundedHttpClient> logger, HttpMessageHandler transport)
    {
        _hosts = hosts;
        _budget = budget;
        _limits = limits;
        _retry = retry;
        _time = time;
        _logger = logger;
        _http = new HttpClient(transport) { Timeout = Timeout.InfiniteTimeSpan };
        foreach (var product in userAgent.Values)
        {
            _http.DefaultRequestHeaders.UserAgent.Add(product);
        }

        _http.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
    }

    internal static SocketsHttpHandler CreateTransport(HttpLimits limits) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        DefaultProxyCredentials = null,
        PreAuthenticate = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = limits.Connect,
        MaxResponseHeadersLength = limits.MaxHeaderKiB,
    };

    public async Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken, RequestPriority priority = RequestPriority.Interactive,
        int? maxBodyBytes = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpFailureException failure;
            try
            {
                using var exchange = await SendAsync(uri, null, _limits.Total, maxBodyBytes ?? _limits.MaxBodyBytes, priority, cancellationToken);
                return await exchange.ReadAllAsync();
            }
            catch (HttpFailureException caught)
            {
                failure = caught;
            }

            var now = _time.GetUtcNow();
            var delay = failure.RetryAt is { } retryAt
                ? (retryAt > now ? retryAt - now : TimeSpan.Zero)
                : _retry.Backoff(attempt, Random.Shared.NextDouble());
            var askedToWait = AskedToWait(failure);
            if (askedToWait)
            {
                _budget.Defer(failure.Host, now + delay);
            }

            if (RetryPolicy.IsTransient(failure) && attempt < _retry.MaxAttempts && delay <= _retry.MaxDelay)
            {
                RetryLog(_logger, failure, Describe(uri), failure.Failure, attempt, _retry.MaxAttempts, (long)delay.TotalMilliseconds);
                await Task.Delay(delay, _time, cancellationToken);
                continue;
            }

            if (askedToWait)
            {
                var until = failure.RetryAt is null ? Pause(failure.Host) : now + delay;
                throw new HttpFailureException(HttpFailure.Deferred, failure.Host,
                    $"{failure.Host} pidió esperar antes de volver a pedir ({(int?)failure.StatusCode}).", failure, failure.StatusCode, until);
            }

            ExceptionDispatchInfo.Throw(failure);
        }
    }

    public DateTimeOffset Pause(string host)
    {
        var until = _time.GetUtcNow() + (_retry.BlockPause * (1 + (RetryPolicy.PauseSpread * Random.Shared.NextDouble())));
        _budget.Defer(host, until);
        return until;
    }

    public async Task<HttpExchange> GetStreamAsync(Uri uri, ByteRange? range, long maxBodyBytes, CancellationToken cancellationToken,
        RequestPriority priority = RequestPriority.Interactive)
    {
        try
        {
            return await SendAsync(uri, range, total: null, maxBodyBytes, priority, cancellationToken);
        }
        catch (HttpFailureException failure) when (AskedToWait(failure))
        {
            var until = failure.RetryAt ?? Pause(failure.Host);
            _budget.Defer(failure.Host, until);
            throw new HttpFailureException(HttpFailure.Deferred, failure.Host,
                $"{failure.Host} pidió esperar antes de volver a pedir ({(int?)failure.StatusCode}).", failure, failure.StatusCode, until);
        }
    }

    public void Dispose() => _http.Dispose();

    private static bool AskedToWait(HttpFailureException failure) =>
        failure.Failure == HttpFailure.Status && (failure.StatusCode == HttpStatusCode.TooManyRequests || failure.RetryAt is not null);

    private async Task<HttpExchange> SendAsync(Uri uri, ByteRange? range, TimeSpan? total, long maxBodyBytes, RequestPriority priority,
        CancellationToken cancellationToken)
    {
        var target = uri;
        for (var redirects = 0; ; redirects++)
        {
            if (_hosts.Refusal(target) is { } refusal)
            {
                throw new HttpFailureException(HttpFailure.Refused, target.IsAbsoluteUri ? target.IdnHost : "", $"Petición rechazada: {refusal}.");
            }

            var host = target.IdnHost;
            await _budget.ReserveAsync(host, priority, _retry.MaxDelay, cancellationToken);

            var exchange = new HttpExchange(host, _limits, total, maxBodyBytes, cancellationToken);
            try
            {
                var started = _time.GetTimestamp();
                using var request = new HttpRequestMessage(HttpMethod.Get, target);
                if (range is not null)
                {
                    request.Headers.Range = new RangeHeaderValue(range.From, null);
                    request.Headers.IfRange = range.Validator;
                }

                var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, exchange.Phase.Token);
                exchange.Response = response;
                var milliseconds = (long)_time.GetElapsedTime(started).TotalMilliseconds;
                var described = Describe(target);
                ResponseLog(_logger, described, (int)response.StatusCode, milliseconds);
                if (RedirectTarget(response, target) is { } next)
                {
                    if (redirects == _limits.MaxRedirects)
                    {
                        throw new HttpFailureException(HttpFailure.Refused, host, $"Petición rechazada: {host} redirige más de {_limits.MaxRedirects} veces.");
                    }

                    exchange.Dispose();
                    target = next;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw StatusFailure(response, host);
                }

                if (response.Content.Headers.ContentEncoding.Any(coding => !coding.Equals("identity", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new HttpFailureException(HttpFailure.Refused, host, $"Petición rechazada: {host} mandó un cuerpo comprimido que no se pidió.");
                }

                exchange.Started();
                return exchange;
            }
            catch (Exception exception) when (exception is not HttpFailureException && exchange.Translate(exception) is { } failure)
            {
                exchange.Dispose();
                throw failure;
            }
            catch
            {
                exchange.Dispose();
                throw;
            }
        }
    }

    private HttpFailureException StatusFailure(HttpResponseMessage response, string host)
    {
        DateTimeOffset? retryAt = response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            ? null
            : response.Headers.RetryAfter switch
            {
                { Delta: { } delta } => _time.GetUtcNow() + delta,
                { Date: { } date } => date,
                _ => null,
            };
        return new HttpFailureException(HttpFailure.Status, host, $"{host} respondió {(int)response.StatusCode}.", statusCode: response.StatusCode, retryAt: retryAt,
            mediaType: response.Content.Headers.ContentType?.MediaType);
    }

    private static Uri? RedirectTarget(HttpResponseMessage response, Uri from) =>
        response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
        && response.Headers.Location is { } location
            ? (location.IsAbsoluteUri ? location : new Uri(from, location))
            : null;

    private static string Describe(Uri uri) => uri.IsAbsoluteUri ? uri.Authority + uri.AbsolutePath : "(URL relativa)";

    [LoggerMessage(Level = LogLevel.Debug, Message = "GET {Target}: {Status} en {Milliseconds} ms")]
    private static partial void ResponseLog(ILogger logger, string target, int status, long milliseconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GET {Target} falló ({Failure}); intento {Attempt} de {MaxAttempts}, se repite en {Milliseconds} ms")]
    private static partial void RetryLog(ILogger logger, Exception exception, string target, HttpFailure failure, int attempt, int maxAttempts, long milliseconds);
}

internal sealed record ByteRange(long From, RangeConditionHeaderValue Validator);

internal sealed class HttpExchange : IDisposable
{
    private const int ChunkBytes = 64 * 1024;

    private readonly string _host;
    private readonly HttpLimits _limits;
    private readonly long _maxBodyBytes;
    private readonly CancellationToken _caller;
    private readonly CancellationTokenSource _total;
    private string _waitingFor = "cabeceras";
    private Stream? _body;
    private long _read;

    internal HttpExchange(string host, HttpLimits limits, TimeSpan? total, long maxBodyBytes, CancellationToken caller)
    {
        _host = host;
        _limits = limits;
        _maxBodyBytes = maxBodyBytes;
        _caller = caller;
        _total = CancellationTokenSource.CreateLinkedTokenSource(caller);
        if (total is { } limit)
        {
            _total.CancelAfter(limit);
        }

        Phase = CancellationTokenSource.CreateLinkedTokenSource(_total.Token);
        Phase.CancelAfter(limits.Headers);
    }

    internal CancellationTokenSource Phase { get; }

    internal HttpResponseMessage? Response { get; set; }

    public HttpStatusCode StatusCode => Response!.StatusCode;

    public HttpResponseHeaders Headers => Response!.Headers;

    public HttpContentHeaders ContentHeaders => Response!.Content.Headers;

    public async ValueTask<int> ReadAsync(Memory<byte> buffer)
    {
        try
        {
            _body ??= await Response!.Content.ReadAsStreamAsync(Phase.Token);
            Phase.CancelAfter(_limits.Idle);
            var read = await _body.ReadAsync(buffer, Phase.Token);
            _read += read;
            return _read > _maxBodyBytes ? throw TooLarge() : read;
        }
        catch (Exception exception) when (exception is not HttpFailureException && Translate(exception) is { } failure)
        {
            throw failure;
        }
    }

    public async Task<byte[]> ReadAllAsync()
    {
        if (ContentHeaders.ContentLength > _maxBodyBytes)
        {
            throw TooLarge();
        }

        var buffer = new MemoryStream();
        var chunk = new byte[ChunkBytes];
        int read;
        while ((read = await ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    public void Dispose()
    {
        _body?.Dispose();
        Response?.Dispose();
        Phase.Dispose();
        _total.Dispose();
    }

    internal void Started() => _waitingFor = "inactividad";

    internal HttpFailureException? Translate(Exception exception) => exception switch
    {
        OperationCanceledException when !_caller.IsCancellationRequested => new HttpFailureException(HttpFailure.Timeout, _host,
            $"{_host} no respondió a tiempo ({(_total.IsCancellationRequested ? "total" : Phase.IsCancellationRequested ? _waitingFor : "conexión")}).", exception),
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => new HttpFailureException(HttpFailure.Tls, _host,
            $"No se estableció TLS con {_host}: el sistema no acepta su certificado o no negoció.", exception),
        HttpRequestException { HttpRequestError: HttpRequestError.ConfigurationLimitExceeded } => new HttpFailureException(HttpFailure.TooLarge, _host,
            $"Las cabeceras de {_host} pasan de {_limits.MaxHeaderKiB} KiB.", exception),
        HttpRequestException => new HttpFailureException(HttpFailure.Network, _host, $"No se pudo hablar con {_host}.", exception),
        IOException => new HttpFailureException(HttpFailure.Network, _host, $"Se cortó la conexión con {_host}.", exception),
        _ => null,
    };

    private HttpFailureException TooLarge() => new(HttpFailure.TooLarge, _host, $"El cuerpo de {_host} pasa de {_maxBodyBytes} bytes.");
}
