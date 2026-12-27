using System.Runtime.Versioning;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Preview;
using FrogLock.Infrastructure.Inspection;
using FrogLock.Infrastructure.Inspection.Isolation.Windows;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Preview;

[SupportedOSPlatform("windows")]
internal sealed record SoundWorkerOptions
{
    public required string WorkerDirectory { get; init; }

    public string ContainerName { get; init; } = MediaWorkerOptions.DefaultContainerName;

    public long MemoryLimitBytes { get; init; } = 256L << 20;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
}

[SupportedOSPlatform("windows")]
internal sealed partial class SoundWorkerClient(SoundWorkerOptions options, TimeProvider time, ILogger<SoundWorkerClient> logger) : ISoundWorker
{
    public async Task<SoundClip> DecodeAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken)
    {
        if (encoded.Length > SoundLimits.Default.MaxEncodedBytes)
        {
            throw new FailureException(new Failure(FailureCode.SoundNotSupported));
        }

        SoundAnswer answer;
        using var worker = await Task.Run(Start, cancellationToken).ConfigureAwait(false);
        try
        {
            answer = await Task.Run(() =>
                {
                    WorkerFrames.WriteRequest(worker.Input,
                        new SoundRequest { Protocol = IpcProtocol.Version, Limits = SoundLimits.Default, EncodedBytes = encoded.Length });
                    SoundFrames.WritePayload(worker.Input, encoded.Span);
                    return SoundFrames.ReadAnswer(worker.Output);
                }, CancellationToken.None)
                .WaitAsync(options.Timeout, time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or InvalidDataException or ObjectDisposedException)
        {
            var reason = exception switch
            {
                TimeoutException => $"no respondió en {options.Timeout.TotalSeconds:0} s",
                InvalidDataException => "respuesta no válida: " + exception.Message,
                _ => "el proceso terminó",
            };
            FailedLog(logger, reason);
            throw WorkerFailedException.Media(reason);
        }

        if (answer.Clip is { } clip)
        {
            return clip;
        }

        RejectedLog(logger, answer.Problem);
        throw new FailureException(new Failure(answer.Problem == SoundProblem.Corrupt ? FailureCode.SoundNotReadable : FailureCode.SoundNotSupported));
    }

    private ContainedWorker Start()
    {
        if (!WorkerSupervisor.TryPrepareContainer(options.ContainerName, options.WorkerDirectory, out var container, out var failure))
        {
            throw Unavailable(failure);
        }

        var launch = new WorkerLaunch(Path.Combine(options.WorkerDirectory, WorkerSupervisor.ExecutableName), container, LessPrivileged: true,
            options.MemoryLimitBytes, Media: true);
        return AppContainerLauncher.TryStart(launch, out var worker, out var exit) ? worker : throw Unavailable(exit.Detail);
    }

    private IsolationUnavailableException Unavailable(string reason) => new(IsolationStatus.Evaluate(new IsolationEvidence
    {
        Mechanism = "Windows AppContainer + Job Object (LPAC, token restringido)",
        LaunchFailure = "Worker de sonido: " + reason,
        LimitsVerified = false,
        OutputAgreed = false,
        InputDigestMatched = false,
        Probes = [],
        MemoryProbe = MemoryProbeOutcome.OtherFailure,
        Diagnostics = reason,
    }, time.GetUtcNow()));

    [LoggerMessage(Level = LogLevel.Warning, Message = "El worker de sonido falló: {Reason}")]
    private static partial void FailedLog(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "El worker de sonido rechazó una muestra: {Problem}")]
    private static partial void RejectedLog(ILogger logger, SoundProblem? problem);
}
