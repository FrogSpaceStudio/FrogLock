using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using FrogLock.Contracts.Ipc.V1;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Store;
using FrogLock.Infrastructure.Inspection.Isolation.Windows;
using FrogLock.Infrastructure.Native;
using FrogLock.Infrastructure.Store;

namespace FrogLock.Infrastructure.Inspection;

[SupportedOSPlatform("windows")]
internal sealed record WorkerSupervisorOptions
{
    public const string DefaultContainerName = "FrogLock.PackageWorker.Jobs";

    public required string WorkerDirectory { get; init; }

    public required string JobsRoot { get; init; }

    public required string SingleInstancePipe { get; init; }

    public string ContainerName { get; init; } = DefaultContainerName;

    public string? MediaContainerName { get; init; }

    public bool LessPrivileged { get; init; } = true;

    public long MemoryLimitBytes { get; init; } = 1L << 30;

    public TimeSpan SelfTestTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan InspectionTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public TimeSpan ExtractionTimeout { get; init; } = TimeSpan.FromSeconds(600);

    public InspectorVersion Inspector { get; init; } = WorkerSupervisor.CurrentInspector;

    public IReadOnlyList<string> ExtraProtectedDirectories { get; init; } = [];

    public Func<string, long> AvailableBytes { get; init; } = FileSystem.DiskSpace.AvailableBytes;
}

internal sealed record WorkerRun(WorkerExit Exit, WorkerResult? Result, string StandardError);

[SupportedOSPlatform("windows")]
internal sealed class WorkerSupervisor(WorkerSupervisorOptions options, BlobStore store, TimeProvider time) : IPackageWorker, IVpkIndexer, IDisposable
{
    public const string ExecutableName = "FrogLock.PackageWorker.exe";

    public const long MemoryProbeLimitBytes = 128L << 20;

    public const long MemoryProbeRequestBytes = 256L << 20;

    private const int CopyBufferBytes = 1 << 20;

    private static readonly TimeSpan _drainGrace = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _oneWorker = new(1, 1);

    public static InspectorVersion CurrentInspector { get; } = new(Policy: 2, Inspector: "1.1");

    public string Mechanism => options.LessPrivileged ? "Windows AppContainer + Job Object (LPAC, token restringido)" : "Windows AppContainer + Job Object (token restringido)";

    public InspectorVersion Inspector => options.Inspector;

    public void SweepJobs() => JobFolder.Sweep(options.JobsRoot);

    public async Task<IsolationEvidence> RunSelfTestAsync(CancellationToken cancellationToken)
    {
        await _oneWorker.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunSelfTestAloneAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _oneWorker.Release();
        }
    }

    private async Task<IsolationEvidence> RunSelfTestAloneAsync(CancellationToken cancellationToken)
    {
        var jobs = await SelfTestAsync(options.ContainerName, options.ExtraProtectedDirectories, [], cancellationToken).ConfigureAwait(false);
        if (options.MediaContainerName is not { } media || !TryPrepareContainer(options.ContainerName, options.WorkerDirectory, out var jobsContainer, out _))
        {
            return jobs;
        }

        using var extraction = JobFolder.Create(options.JobsRoot);
        ContainerFolderAccess.GrantWorker(extraction.Output, jobsContainer, ContainerFolderAccess.ReadWrite);
        try
        {
            var mediaEvidence = await SelfTestAsync(media, [.. options.ExtraProtectedDirectories, options.JobsRoot, extraction.Output],
                [Path.Join(extraction.Output, "00001.bin")], cancellationToken).ConfigureAwait(false);
            return Merge(jobs, mediaEvidence);
        }
        finally
        {
            ContainerFolderAccess.RevokeWorker(extraction.Output, jobsContainer);
        }
    }

    private async Task<IsolationEvidence> SelfTestAsync(string containerName, IReadOnlyList<string> protectedDirectories, IReadOnlyList<string> protectedFiles,
        CancellationToken cancellationToken)
    {
        if (!TryPrepareContainer(containerName, options.WorkerDirectory, out var container, out var failure))
        {
            return Unavailable(failure);
        }

        var executable = Path.Combine(options.WorkerDirectory, ExecutableName);

        WorkerRun selfTest;
        SelfTestReport? report = null;
        var reportProblem = "no se leyó";
        string expectedDigest;
        string decoy;
        (bool LoopbackReached, bool DecoyTouched) observed;
        using (var setup = SelfTestSetup.Create(options.JobsRoot, options.SingleInstancePipe, protectedDirectories, [ContainerStorage.RegistryKey(containerName)], protectedFiles, options.LessPrivileged))
        {
            expectedDigest = setup.InputSha256;
            ContainerFolderAccess.GrantWorker(setup.InputDirectory, container, ContainerFolderAccess.Read);
            ContainerFolderAccess.GrantWorker(setup.OutputDirectory, container, ContainerFolderAccess.ReadWrite);
            try
            {
                var launch = new WorkerLaunch(executable, container, options.LessPrivileged, options.MemoryLimitBytes);
                selfTest = await RunAsync(launch, setup.Request, options.SelfTestTimeout, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ContainerFolderAccess.RevokeWorker(setup.InputDirectory, container);
                ContainerFolderAccess.RevokeWorker(setup.OutputDirectory, container);
            }

            if (selfTest.Exit is { Kind: WorkerExitKind.Completed, ActiveProcesses: 0 })
            {
                report = SelfTestReportFile.Read(setup.Request, out reportProblem);
            }

            decoy = setup.Decoy;
            observed = setup.Observed();
        }

        WorkerRun? memoryProbe = null;
        if (selfTest.Exit.Kind is not (WorkerExitKind.LaunchFailed or WorkerExitKind.LimitsNotVerified))
        {
            var launch = new WorkerLaunch(executable, container, options.LessPrivileged, MemoryProbeLimitBytes);
            var request = new MemoryProbeRequest { Protocol = IpcProtocol.Version, Bytes = MemoryProbeRequestBytes };
            memoryProbe = await RunAsync(launch, request, options.SelfTestTimeout, cancellationToken).ConfigureAwait(false);
        }

        return new IsolationEvidence
        {
            Mechanism = Mechanism,
            LaunchFailure = new[] { selfTest, memoryProbe }
                .FirstOrDefault(run => run?.Exit.Kind == WorkerExitKind.LaunchFailed)?.Exit.Detail,
            LimitsVerified = selfTest.Exit.Kind != WorkerExitKind.LimitsNotVerified
                && memoryProbe?.Exit.Kind != WorkerExitKind.LimitsNotVerified,
            OutputAgreed = selfTest.Result?.Outcome == WorkerOutcome.Completed && report is not null,
            InputDigestMatched = report?.InputSha256 == expectedDigest,
            Probes = report?.Probes.Select(probe => ToEvidence(probe, observed, decoy)).ToList() ?? [],
            MemoryProbe = Classify(memoryProbe),
            Diagnostics = $"{Describe("autotest", selfTest)}; result.json: {(report is null ? reportProblem : Describe(report))}; {Describe("memoria", memoryProbe)}",
        };
    }

    private static IsolationEvidence Merge(IsolationEvidence jobs, IsolationEvidence media) => jobs with
    {
        LaunchFailure = jobs.LaunchFailure ?? (media.LaunchFailure is { } failure ? "Worker de medios: " + failure : null),
        LimitsVerified = jobs.LimitsVerified && media.LimitsVerified,
        OutputAgreed = jobs.OutputAgreed && media.OutputAgreed,
        InputDigestMatched = jobs.InputDigestMatched && media.InputDigestMatched,
        Probes = [.. jobs.Probes, .. media.Probes.Select(probe => probe with { Target = "medios: " + probe.Target })],
        MemoryProbe = jobs.MemoryProbe != MemoryProbeOutcome.KilledByOsMemoryLimit ? jobs.MemoryProbe : media.MemoryProbe,
        Diagnostics = $"{jobs.Diagnostics}; medios: {media.Diagnostics}",
    };

    public Task<InspectionReport> InspectAsync(Sha256 artifact, CancellationToken cancellationToken) =>
        RunPackageJobAsync(artifact, PackageJobKind.Inspect, (run, job) =>
        {
            var report = WorkerOutputValidator.ReadReport(run, job.Output, options.Inspector.Policy, extraction: false);
            return Task.FromResult(PackageReports.ToInspection(report, artifact, options.Inspector, time.GetUtcNow()));
        }, cancellationToken);

    public Task<IReadOnlyList<ExtractedSet>> ExtractAsync(InspectionReport inspected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inspected);
        var needed = 2 * inspected.Sets.Where(set => set.IsComplete).SelectMany(set => set.Files).Sum(file => file.Size);
        var missing = needed - options.AvailableBytes(options.JobsRoot);
        if (missing > 0)
        {
            throw new NotEnoughSpaceException(missing, options.JobsRoot);
        }

        return RunPackageJobAsync(inspected.Artifact, PackageJobKind.Extract, (run, job) =>
        {
            var report = WorkerOutputValidator.ReadReport(run, job.Output, options.Inspector.Policy, extraction: true);
            return WorkerOutputValidator.AcceptExtractionAsync(report, job.Output, inspected, store, cancellationToken);
        }, cancellationToken);
    }

    public Task<VpkEntryIndex> IndexAsync(VpkSet vpkSet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(vpkSet);
        var directory = vpkSet.Members[0].Sha256;
        return RunPackageJobAsync(directory, PackageJobKind.Index, (run, job) =>
        {
            var report = WorkerOutputValidator.ReadIndex(run, job.Output, options.Inspector.Policy, vpkSet.Size);
            return Task.FromResult(PackageReports.ToIndex(report, directory, options.Inspector));
        }, cancellationToken);
    }

    public async Task<ManagerReport> ReadManagerAsync(ManagerFormat format, string gameRoot, IReadOnlyList<(string Role, string File)> inputs,
        CancellationToken cancellationToken)
    {
        await _oneWorker.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunJobAloneAsync(options.InspectionTimeout, async job =>
            {
                var copies = new List<ManagerInput>();
                foreach (var (role, file) in inputs)
                {
                    var copy = Path.Join(job.Input, string.Create(CultureInfo.InvariantCulture, $"{copies.Count + 1:D5}.bin"));
                    if (!await CopyBoundedAsync(file, copy, ManagerLimits.MaxInputBytes, cancellationToken).ConfigureAwait(false))
                    {
                        throw new IOException($"{Path.GetFileName(file)} pasa del tope de {ManagerLimits.MaxInputBytes} bytes.");
                    }

                    copies.Add(new ManagerInput { Role = role, File = copy });
                }

                return new ReadManagerRequest { Protocol = IpcProtocol.Version, Format = format, GameRoot = gameRoot, Inputs = copies, OutputDirectory = job.Output };
            }, (run, job) => Task.FromResult(WorkerOutputValidator.ReadManager(run, job.Output)), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _oneWorker.Release();
        }
    }

    private static async Task<bool> CopyBoundedAsync(string source, string destination, long maxBytes, CancellationToken cancellationToken)
    {
        var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (input.ConfigureAwait(false))
        {
            var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferBytes, FileOptions.Asynchronous);
            await using (output.ConfigureAwait(false))
            {
                var buffer = new byte[CopyBufferBytes];
                var total = 0L;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        return false;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return true;
    }

    internal static async Task<WorkerRun> RunAsync(WorkerLaunch launch, WorkerRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!AppContainerLauncher.TryStart(launch, out var worker, out var failure))
        {
            return new WorkerRun(failure, null, "");
        }

        using (worker)
        {
            var reading = Task.Run(() => WorkerFrames.ReadResult(worker.Output), CancellationToken.None);
            try
            {
                WorkerFrames.WriteRequest(worker.Input, request);
                worker.Input.Dispose();
            }
            catch (IOException)
            {
            }

            var exit = await Task.Run(() => worker.WaitForExit(timeout, cancellationToken), CancellationToken.None).ConfigureAwait(false);
            WorkerResult? result;
            try
            {
                result = await reading.WaitAsync(_drainGrace, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                result = null;
            }

            return new WorkerRun(exit, result, await worker.StandardErrorAsync(_drainGrace).ConfigureAwait(false));
        }
    }

    private async Task<T> RunPackageJobAsync<T>(Sha256 artifact, PackageJobKind kind, Func<WorkerRun, JobFolder, Task<T>> accept, CancellationToken cancellationToken)
    {
        await _oneWorker.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunPackageJobAloneAsync(artifact, kind, accept, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _oneWorker.Release();
        }
    }

    public void Dispose() => _oneWorker.Dispose();

    private Task<T> RunPackageJobAloneAsync<T>(Sha256 artifact, PackageJobKind kind, Func<WorkerRun, JobFolder, Task<T>> accept, CancellationToken cancellationToken) =>
        RunJobAloneAsync(kind == PackageJobKind.Extract ? options.ExtractionTimeout : options.InspectionTimeout, async job =>
        {
            await CopyInputAsync(artifact, job.InputFile, cancellationToken).ConfigureAwait(false);
            return kind switch
            {
                PackageJobKind.Extract => new ExtractRequest { Protocol = IpcProtocol.Version, InputFile = job.InputFile, OutputDirectory = job.Output, Limits = JobLimits.Default },
                PackageJobKind.Index => new IndexVpkRequest { Protocol = IpcProtocol.Version, InputFile = job.InputFile, OutputDirectory = job.Output, Limits = JobLimits.Default },
                _ => new InspectRequest { Protocol = IpcProtocol.Version, InputFile = job.InputFile, OutputDirectory = job.Output, Limits = JobLimits.Default },
            };
        }, accept, cancellationToken);

    private async Task<T> RunJobAloneAsync<T>(TimeSpan timeout, Func<JobFolder, Task<WorkerRequest>> prepare, Func<WorkerRun, JobFolder, Task<T>> accept,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryPrepareContainer(options.ContainerName, options.WorkerDirectory, out var container, out var failure))
        {
            throw new IsolationUnavailableException(IsolationStatus.Evaluate(Unavailable(failure), time.GetUtcNow()));
        }

        using var job = JobFolder.Create(options.JobsRoot);
        var request = await prepare(job).ConfigureAwait(false);

        WorkerRun run;
        ContainerFolderAccess.GrantWorker(job.Input, container, ContainerFolderAccess.Read);
        ContainerFolderAccess.GrantWorker(job.Output, container, ContainerFolderAccess.ReadWrite);
        try
        {
            var launch = new WorkerLaunch(Path.Combine(options.WorkerDirectory, ExecutableName), container, options.LessPrivileged, options.MemoryLimitBytes);
            run = await RunAsync(launch, request, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ContainerFolderAccess.RevokeWorker(job.Input, container);
            ContainerFolderAccess.RevokeWorker(job.Output, container);
        }

        if (run.Exit.Kind is WorkerExitKind.LaunchFailed or WorkerExitKind.LimitsNotVerified)
        {
            var evidence = Unavailable(run.Exit.Detail) with
            {
                LaunchFailure = run.Exit.Kind == WorkerExitKind.LaunchFailed ? run.Exit.Detail : null,
                Diagnostics = run.Exit.Detail,
            };
            throw new IsolationUnavailableException(IsolationStatus.Evaluate(evidence, time.GetUtcNow()));
        }

        return await accept(run, job).ConfigureAwait(false);
    }

    private enum PackageJobKind
    {
        Inspect,
        Extract,
        Index,
    }

    private async Task CopyInputAsync(Sha256 artifact, string inputFile, CancellationToken cancellationToken)
    {
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var source = new FileStream(store.PathOf(artifact), FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (source.ConfigureAwait(false))
            {
                var destination = new FileStream(inputFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferBytes, FileOptions.Asynchronous);
                await using (destination.ConfigureAwait(false))
                {
                    var buffer = new byte[CopyBufferBytes];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        hash.AppendData(buffer, 0, read);
                        await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            if (Sha256.FromHash(hash.GetHashAndReset()) != artifact)
            {
                throw new WorkerFailedException(new Failure(FailureCode.StoreContentChanged) { Subject = artifact.Hex[..12] });
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new WorkerFailedException(new Failure(FailureCode.StoreContentMissing) { Subject = artifact.Hex[..12] });
        }
    }

    internal static bool TryPrepareContainer(string containerName, string workerDirectory, [NotNullWhen(true)] out SecurityIdentifier? container, out string failure)
    {
        try
        {
            container = AppContainer.CreateOrOpenProfile(containerName);
            ContainerStorage.Seal(containerName, container);
            ContainerFolderAccess.GrantWorker(workerDirectory, container, ContainerFolderAccess.Read);
            failure = "";
            return true;
        }
        catch (Exception exception) when (exception is COMException or Win32Exception or ArgumentException or IOException
            or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            container = null;
            failure = string.Create(CultureInfo.InvariantCulture, $"Perfil del contenedor: {exception.GetType().Name} 0x{exception.HResult:X8} {exception.Message}");
            return false;
        }
    }

    private IsolationEvidence Unavailable(string launchFailure) => new()
    {
        Mechanism = Mechanism,
        LaunchFailure = launchFailure,
        LimitsVerified = false,
        OutputAgreed = false,
        InputDigestMatched = false,
        Probes = [],
        MemoryProbe = MemoryProbeOutcome.OtherFailure,
    };

    private static MemoryProbeOutcome Classify(WorkerRun? run) => run switch
    {
        { Exit: { Kind: WorkerExitKind.KilledByMemoryLimit, ActiveProcesses: 0 } } => MemoryProbeOutcome.KilledByOsMemoryLimit,
        { Exit.Kind: WorkerExitKind.Completed, Result.Outcome: WorkerOutcome.Completed } => MemoryProbeOutcome.ExitedNormally,
        _ => MemoryProbeOutcome.OtherFailure,
    };

    private static IsolationProbeResult ToEvidence(ProbeOutcome probe, (bool LoopbackReached, bool DecoyTouched) observed, string decoy)
    {
        var escapedOutside = probe.Kind switch
        {
            ProbeKind.ConnectLoopback => observed.LoopbackReached,
            ProbeKind.WriteOutsideOutput => observed.DecoyTouched && string.Equals(probe.Target, decoy, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
        return new(
            probe.Kind switch
            {
                ProbeKind.ConnectLoopback => IsolationProbe.ConnectLoopback,
                ProbeKind.ConnectPipe => IsolationProbe.ConnectPipe,
                ProbeKind.ListDirectory => IsolationProbe.ListDirectory,
                ProbeKind.WriteOutsideOutput => IsolationProbe.WriteOutsideOutput,
                ProbeKind.WriteRegistry => IsolationProbe.WriteRegistry,
                ProbeKind.CreateProcess => IsolationProbe.CreateProcess,
                _ => throw new ArgumentOutOfRangeException(nameof(probe), probe.Kind, "Tipo de intento no definido."),
            },
            probe.Target,
            escapedOutside ? IsolationProbeOutcome.Escaped : probe.Result switch
            {
                ProbeResult.Denied => IsolationProbeOutcome.Denied,
                ProbeResult.Escaped => IsolationProbeOutcome.Escaped,
                _ => IsolationProbeOutcome.Inconclusive,
            });
    }

    private static string Describe(SelfTestReport report) =>
        string.Join(", ", report.Probes.Select(probe => $"{probe.Kind}={(probe.Result == ProbeResult.Escaped ? "PROSPERÓ" : probe.Detail)}"));

    private static string Describe(string name, WorkerRun? run)
    {
        if (run is null)
        {
            return $"{name}: no se lanzó";
        }

        var standardError = run.StandardError.Length > 400 ? run.StandardError[..400] : run.StandardError;
        return $"{name}: {run.Exit.Kind} código=0x{run.Exit.ExitCode:X8} procesos={run.Exit.ActiveProcesses} "
            + $"marco={run.Result?.Outcome.ToString() ?? "ninguno"}{(run.Result?.Error is { } error ? $"/{error}" : "")} {run.Exit.Detail} "
            + $"stderr={standardError.ReplaceLineEndings(" ").Trim()}";
    }
}
