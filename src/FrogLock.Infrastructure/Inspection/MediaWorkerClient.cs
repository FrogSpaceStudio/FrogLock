using System.Runtime.Versioning;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Inspection;
using FrogLock.Core.Inspection.Media;
using FrogLock.Infrastructure.Inspection.Isolation.Windows;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Inspection;

[SupportedOSPlatform("windows")]
internal sealed record MediaWorkerOptions
{
    public const string DefaultContainerName = "FrogLock.PackageWorker.Media";

    public required string WorkerDirectory { get; init; }

    public string ContainerName { get; init; } = DefaultContainerName;

    public long MemoryLimitBytes { get; init; } = 256L << 20;

    public bool LessPrivileged { get; init; } = true;

    public TimeSpan ThumbnailTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public int RecycleAfter { get; init; } = 200;

    public TimeSpan IdleAfter { get; init; } = TimeSpan.FromMinutes(1);

    public MediaLimits Limits { get; init; } = MediaLimits.Default;
}

[SupportedOSPlatform("windows")]
internal sealed partial class MediaWorkerClient(MediaWorkerOptions options, TimeProvider time, ILogger<MediaWorkerClient> logger) : IMediaWorker, IDisposable
{
    public const string DecoderVersion = "skia-3.119.4/media-1";

    private readonly SemaphoreSlim _one = new(1, 1);
    private ContainedWorker? _worker;
    private ITimer? _idle;
    private int _served;
    private int _nextId;

    public string Decoder => DecoderVersion;

    private string Mechanism => options.LessPrivileged ? "Windows AppContainer + Job Object (LPAC, token restringido)" : "Windows AppContainer + Job Object (token restringido)";

    internal int Launches { get; private set; }

    internal bool IsRunning => _worker is not null;

    public async Task<Thumbnail> DecodeAsync(ReadOnlyMemory<byte> encoded, ThumbnailSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (encoded.Length > options.Limits.MaxEncodedBytes)
        {
            throw new ThumbnailUnavailableException($"La imagen ocupa {encoded.Length} bytes; el tope es {options.Limits.MaxEncodedBytes}.");
        }

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var worker = _worker ?? Start();
            var request = new ThumbnailRequest
            {
                Id = ++_nextId,
                MaxSide = Math.Clamp(spec.MaxSide, 1, options.Limits.MaxOutputSide),
                Blur = spec.Blur,
                EncodedBytes = encoded.Length,
            };

            MediaAnswer answer;
            try
            {
                answer = await Task.Run(() =>
                    {
                        MediaFrames.WriteRequest(worker.Input, request, encoded.Span);
                        return MediaFrames.ReadAnswer(worker.Output, request);
                    }, CancellationToken.None)
                    .WaitAsync(options.ThumbnailTimeout, time, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or IOException or InvalidDataException or ObjectDisposedException)
            {
                var reason = exception switch
                {
                    TimeoutException => $"no respondió en {options.ThumbnailTimeout.TotalSeconds:0} s",
                    InvalidDataException => "respuesta no válida: " + exception.Message,
                    _ => "el proceso terminó",
                };
                Recycle();
                WorkerFailedLog(logger, reason);
                throw WorkerFailedException.Media(reason);
            }

            if (++_served >= options.RecycleAfter)
            {
                Recycle();
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (answer.Image is { } image)
            {
                return image;
            }

            RejectedLog(logger, answer.Problem);
            throw new ThumbnailUnavailableException($"El worker de medios rechazó la imagen: {answer.Problem}.");
        }
        finally
        {
            _idle ??= time.CreateTimer(_ => StopIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _idle.Change(options.IdleAfter, Timeout.InfiniteTimeSpan);
            _one.Release();
        }
    }

    public void Dispose()
    {
        _idle?.Dispose();
        Recycle();
        _one.Dispose();
    }

    private ContainedWorker Start()
    {
        if (!WorkerSupervisor.TryPrepareContainer(options.ContainerName, options.WorkerDirectory, out var container, out var failure))
        {
            throw Unavailable(failure);
        }

        var launch = new WorkerLaunch(Path.Combine(options.WorkerDirectory, WorkerSupervisor.ExecutableName), container, options.LessPrivileged, options.MemoryLimitBytes, Media: true);
        if (!AppContainerLauncher.TryStart(launch, out var worker, out var exit))
        {
            throw Unavailable(exit.Detail);
        }

        try
        {
            WorkerFrames.WriteRequest(worker.Input, new MediaRequest { Protocol = IpcProtocol.Version, Limits = options.Limits });
        }
        catch (IOException exception)
        {
            worker.Dispose();
            throw WorkerFailedException.Media("no aceptó la sesión: " + exception.Message);
        }

        Launches++;
        _served = 0;
        _worker = worker;
        return worker;
    }

    private void StopIfIdle()
    {
        try
        {
            if (!_one.Wait(0))
            {
                return;
            }

            Recycle();
            _one.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Recycle()
    {
        _worker?.Dispose();
        _worker = null;
    }

    private IsolationUnavailableException Unavailable(string reason) => new(IsolationStatus.Evaluate(new IsolationEvidence
    {
        Mechanism = Mechanism,
        LaunchFailure = "Worker de medios: " + reason,
        LimitsVerified = false,
        OutputAgreed = false,
        InputDigestMatched = false,
        Probes = [],
        MemoryProbe = MemoryProbeOutcome.OtherFailure,
        Diagnostics = reason,
    }, time.GetUtcNow()));

    [LoggerMessage(Level = LogLevel.Warning, Message = "El worker de medios falló y se recicla: {Reason}")]
    private static partial void WorkerFailedLog(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "El worker de medios rechazó una imagen: {Problem}")]
    private static partial void RejectedLog(ILogger logger, ThumbnailProblem? problem);
}
