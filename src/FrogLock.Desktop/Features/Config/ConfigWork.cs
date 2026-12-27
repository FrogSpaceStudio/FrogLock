using System.Collections.Concurrent;
using Avalonia.Threading;
using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Core.Personalization;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Config;

public abstract class ConfigWork(OperationKind kind, FailureCode writeFailed, InstallationState installations, LaunchRequests requests, TimeProvider time)
{
    public const string Save = "save";
    public const string UseMine = "use-mine";
    public const string Adopt = "adopt";

    internal const int Retries = 10;
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly ConcurrentDictionary<Guid, ConfigOutcome> _outcomes = new();

    public OperationKind Kind { get; } = kind;

    public Failure WriteFailed { get; } = new(writeFailed);

    public ConfigOutcome? TakeOutcome(Guid operation) => _outcomes.TryRemove(operation, out var outcome) ? outcome : null;

    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await installations.Loaded.WaitAsync(cancellationToken).ConfigureAwait(false);

        var (selected, ports) = await Dispatcher.UIThread.InvokeAsync(() => (installations.Selected, installations.Ports));
        if (selected is null || selected.Id.ToString() != operation.InstallationId)
        {
            return;
        }

        if (ports is null)
        {
            throw new FailureException(WriteFailed);
        }

        var answer = requests.Take(operation.Input) ? LaunchRequests.ModeOf(operation.Input) : Save;
        var outcome = await SaveAsync(operation.Id).ConfigureAwait(false);
        for (var retry = 0; retry < Retries && outcome.KeptAt is null && IsBusy(FailureOf(outcome)); retry++)
        {
            await Task.Delay(RetryDelay, time, cancellationToken).ConfigureAwait(false);
            outcome = await SaveAsync(Guid.CreateVersion7()).ConfigureAwait(false);
        }

        _outcomes[operation.Id] = outcome;
        if (FailureOf(outcome) is { } failure)
        {
            throw new FailureException(failure);
        }

        Task<ConfigOutcome> SaveAsync(Guid id) =>
            SaveCoreAsync(id, selected.Id, ports, installations.ReadBuild(), installations.EvaluateNow().Config, answer, cancellationToken);
    }

    protected string Answer(string answer) => requests.Keep(answer);

    protected abstract Task<ConfigOutcome> SaveCoreAsync(
        Guid operation, Guid installation, InstallationPorts ports, string build, Capability config, string answer, CancellationToken cancellationToken);

    protected abstract Failure? FailureOf(ConfigOutcome outcome);

    private static bool IsBusy(Failure? failure) => failure?.Code is FailureCode.AutoexecInstallationBusy or FailureCode.ConVarsInstallationBusy;
}
