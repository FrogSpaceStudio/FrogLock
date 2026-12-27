using Avalonia.Threading;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Launch;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Launch;

public sealed record LaunchQuestion(LaunchMode Mode)
{
    public IReadOnlyList<LaunchWarning> Warnings { get; init; } = [];

    public ProfilePlan? Unapplied { get; init; }

    public Capability? Apply { get; init; }

    public Failure? NotApplied { get; init; }

    public IReadOnlyDictionary<Guid, string> Names { get; init; } = new Dictionary<Guid, string>();

    public DeploymentPlan? Retire { get; init; }

    public Capability? Unavailable { get; init; }

    public bool CanConfirm => Unavailable is null && Retire is not { CanApply: false };
}

public sealed record LaunchConfirmRoute(LaunchQuestion Question, TaskCompletionSource<bool> Answer) : Route;

public sealed class LaunchQuestions(Overlays overlays)
{
    public async Task<bool> AskAsync(LaunchQuestion question, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await overlays.OpenWhenFreeAsync(new LaunchConfirmRoute(question, answer), cancellationToken).ConfigureAwait(false);
        await using var cancel = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (answer.TrySetResult(false) && overlays.Current is LaunchConfirmViewModel open && open.Answers(answer))
            {
                overlays.Close();
            }
        }));
        return await answer.Task.ConfigureAwait(false);
    }
}
