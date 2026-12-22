using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Migration;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Migration;

public enum ImportStage
{
    Copying,

    Applying,

    Done,

    Failed,

    Cancelled,
}

public sealed record ImportRun(ImportPreview Preview, IReadOnlySet<ModManager?> Chosen, ImportOrder Order, Guid? LoadedInto, ImportStage Stage)
{
    public string Input { get; } = Order.ToInput();

    public Guid? Operation { get; init; }

    public long Completed { get; init; }

    public ImportOutcome? Outcome { get; init; }

    public Failure? Failure { get; init; }

    public string? Installation { get; init; }

    public OriginalsRemoval? Removal { get; init; }

    public IReadOnlyList<GameModFile> Originals { get; init; } = [];

    public bool Answered { get; init; }
}

public sealed record OriginalsRemoval(string Input)
{
    public long Completed { get; init; }

    public RemovedOriginals? Outcome { get; init; }

    public Failure? Failure { get; init; }

    public bool IsRunning => Outcome is null && Failure is null;
}

public sealed partial class MigrationState : ObservableObject
{
    private readonly FindOtherMods _find;
    private readonly RunImport _import;
    private readonly OperationQueue _queue;
    private readonly CancelOperation _cancel;
    private readonly InstallationState _installations;
    private readonly ProbeGameState _probe;
    private readonly CurrentSettings _settings;
    private readonly UpdateSetting _update;
    private readonly ApplyWaiting _apply;
    private readonly ILogger<MigrationState> _logger;

    public MigrationState(FindOtherMods find, RunImport import, OperationQueue queue, CancelOperation cancel, InstallationState installations,
        ProbeGameState probe, CurrentSettings settings, UpdateSetting update, ApplyWaiting apply, ILogger<MigrationState> logger)
    {
        _find = find;
        _import = import;
        _queue = queue;
        _cancel = cancel;
        _installations = installations;
        _probe = probe;
        _settings = settings;
        _update = update;
        _apply = apply;
        _logger = logger;
        queue.Changed += operation =>
        {
            if (operation.Kind == OperationKind.Migration)
            {
                Dispatcher.UIThread.Post(() => OnOperation(operation));
            }
            else if (operation.Kind == OperationKind.RemoveOriginals)
            {
                Dispatcher.UIThread.Post(() => OnRemoval(operation));
            }
        };
    }

    [ObservableProperty]
    public partial ImportRun? Run { get; private set; }

    internal Task Finishing { get; private set; } = Task.CompletedTask;

    public async Task<bool> MayHaveModsAsync()
    {
        if (_installations is not { Selected.Installation.Root: { } root, Ports: { } ports })
        {
            return false;
        }

        try
        {
            return await Task.Run(() => _find.MayHaveMods(root, GameInfoOf(ports)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            NotLookedLog(_logger, exception);
            return false;
        }
    }

    public async Task<ImportPreview> LookAsync(CancellationToken cancellationToken) =>
        _installations is { Selected.Installation.Root: { } root, Ports: { } ports }
            ? await Task.Run(() => _find.ExecuteAsync(root, GameInfoOf(ports), cancellationToken), cancellationToken)
            : ImportPreview.Nothing;

    public async Task StartAsync(ImportPreview preview, IReadOnlySet<ModManager?> chosen, ImportOrder order, Guid? loadedInto)
    {
        var answered = !_settings.Get(SettingsRegistry.LoadsAlone);
        var run = Run = new ImportRun(preview, chosen, order, loadedInto, ImportStage.Copying) { Answered = answered, Installation = _installations.InstallationId };
        try
        {
            await _queue.EnqueueAsync(OperationKind.Migration, null, run.Input,
                batch => _update.Write(batch, SettingsRegistry.LoadsAlone, true), CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or System.Data.Common.DbException)
        {
            await TakeBackAsync(run);
            Run = run with { Stage = ImportStage.Failed, Failure = Failure.Of(exception) };
        }
    }

    public async Task StartFreshAsync()
    {
        await AnswerAsync(true);
        await _apply.ExecuteAsync();
    }

    public Task CancelAsync() => Run is { Stage: ImportStage.Copying, Operation: { } operation } ? _cancel.ExecuteAsync(operation, CancellationToken.None) : Task.CompletedTask;

    public async Task RemoveOriginalsAsync()
    {
        if (Run is not { Stage: ImportStage.Done, Originals.Count: > 0, Removal: null or { IsRunning: false, Outcome: null } } run
            || run.Installation is not { } installation || installation != _installations.InstallationId)
        {
            return;
        }

        var removal = new OriginalsRemoval(new OriginalFiles([.. run.Originals.Select(file => file.Path)]).ToInput());
        Run = run with { Removal = removal };
        try
        {
            await _queue.EnqueueAsync(OperationKind.RemoveOriginals, installation, removal.Input, CancellationToken.None);
        }
        catch (InvalidOperationException exception)
        {
            Show(removal.Input, current => current with { Failure = Failure.Of(exception) });
        }
    }

    public void Forget() => Run = null;

    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var outcome = await _import.ExecuteAsync(ImportOrder.Parse(operation.Input), new Followed(progress, step => Dispatcher.UIThread.Post(() => Show(operation.Input, step))),
            cancellationToken).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (Run is { } run && run.Input == operation.Input)
            {
                Run = run with { Outcome = outcome, Originals = OriginalFiles.Of(run.Preview, run.Order, outcome) };
            }
        });
    }

    public async Task RemoveAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (_installations is not { Selected: { } selected, Ports: { } ports } || selected.Id.ToString() != operation.InstallationId)
        {
            throw new FailureException(new Failure(FailureCode.OriginalsNotRemoved));
        }

        var outcome = await ports.RemoveOriginals.ExecuteAsync(OriginalFiles.Parse(operation.Input), _installations.EvaluateNow().Apply,
            _probe.Execute(selected.Installation) == GameRunState.Closed,
            new Followed(progress, step => Dispatcher.UIThread.Post(() => Show(operation.Input, removal => removal with { Completed = step.Completed }))),
            cancellationToken).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() => Show(operation.Input, removal => removal with { Outcome = outcome }));
    }

    private Task AnswerAsync(bool alone) => _update.ExecuteAsync(SettingsRegistry.LoadsAlone, alone, CancellationToken.None);

    private Task TakeBackAsync(ImportRun run) => run.Answered ? AnswerAsync(false) : Task.CompletedTask;

    private ReadOnlyMemory<byte> GameInfoOf(InstallationPorts ports) => ports.Tree.Observe(_installations.ReadBuild()).GameInfo;

    private void Show(string input, OperationProgress progress)
    {
        if (Run is { Stage: ImportStage.Copying } run && run.Input == input)
        {
            Run = run with { Completed = progress.Completed };
        }
    }

    private void Show(string input, Func<OriginalsRemoval, OriginalsRemoval?> change)
    {
        if (Run is { Removal: { } removal } run && removal.Input == input)
        {
            Run = run with { Removal = change(removal) };
        }
    }

    private void OnRemoval(Operation operation)
    {
        if (operation.State == OperationState.Failed)
        {
            Show(operation.Input, removal => removal with { Failure = operation.Failure ?? new Failure(FailureCode.OriginalsNotRemoved) });
        }
        else if (operation.State == OperationState.Cancelled)
        {
            Show(operation.Input, _ => null);
        }
    }

    private void OnOperation(Operation operation)
    {
        if (Run is { Stage: ImportStage.Copying, Operation: null } run && run.Input == operation.Input)
        {
            Run = run with { Operation = operation.Id };
        }

        if (operation.State is OperationState.Succeeded or OperationState.Failed or OperationState.Cancelled)
        {
            Finishing = FinishAsync(operation);
        }
    }

    private async Task FinishAsync(Operation operation)
    {
        bool IsMine() => Run?.Input == operation.Input;
        var arrived = operation.State == OperationState.Succeeded && Run?.Outcome is not { Mods: 0 };
        if (IsMine() && arrived)
        {
            Run = Run! with { Stage = ImportStage.Applying };
        }

        try
        {
            if (IsMine() && !arrived)
            {
                await TakeBackAsync(Run!);
            }

            await _apply.ExecuteAsync();
        }
        finally
        {
            if (IsMine())
            {
                Run = Run! with
                {
                    Stage = operation.State switch
                    {
                        OperationState.Succeeded => ImportStage.Done,
                        OperationState.Cancelled => ImportStage.Cancelled,
                        _ => ImportStage.Failed,
                    },
                    Failure = operation.Failure,
                };
            }
        }
    }

    private sealed class Followed(IProgress<OperationProgress> queue, Action<OperationProgress> show) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value)
        {
            queue.Report(value);
            show(value);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo mirar si hay mods de otros gestores")]
    private static partial void NotLookedLog(ILogger logger, Exception exception);
}
