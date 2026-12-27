using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Desktop.Controls;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModFiles;

public sealed partial class ModFilesViewModel
{
    [ObservableProperty]
    public partial string? Failure { get; private set; }

    public event Action<Sha256>? ReviewRequested;

    public event Action<Guid>? UpdateRequested;

    internal Task Acting { get; private set; } = Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwitchAsync(FileTile tile) =>
        tile.CanSwitch ? ChooseAsync((entry, chosen) => Switched(entry, chosen, SetOf(entry, tile))) : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwitchVariantAsync(VariantRow variant) =>
        variant.CanSwitch ? ChooseAsync((entry, chosen) => Switched(entry, chosen, SetOf(entry, variant))) : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PutFirstAsync(FileTile tile) => ChooseAsync((entry, chosen) => First(chosen, SetOf(entry, tile)));

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PutVariantFirstAsync(VariantRow variant) => ChooseAsync((entry, chosen) => First(chosen, SetOf(entry, variant)));

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwapAsync() => ChooseAsync((_, chosen) => chosen is [var first, var second] ? [second, first] : null);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DownloadAsync(FileTile tile) =>
        tile.CanDownload && _page is { } page && page.Release.Files.FirstOrDefault(file => file.Id == tile.File) is { } file
            ? ActOnDownloadAsync(tile, () => _install.ExecuteAsync(page.Release, page.Item.Name, [file], CancellationToken.None))
            : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CancelAsync(FileTile tile) =>
        tile is { State: FileTileState.Queued or FileTileState.Downloading or FileTileState.Waiting, Job: { } job }
            ? ActAsync(() => _cancel.ExecuteAsync(job, CancellationToken.None), failure => Failure = failure)
            : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ResumeAsync(FileTile tile) =>
        tile is { State: FileTileState.Paused, CanDownload: true, Job: { } job }
            ? ActOnDownloadAsync(tile, () => _resume.ExecuteAsync(job, CancellationToken.None))
            : Task.CompletedTask;

    [RelayCommand]
    private void Review(FileTile tile)
    {
        if (tile.Package is { } package)
        {
            ReviewRequested?.Invoke(package);
        }
    }

    [RelayCommand]
    private void Update()
    {
        if (OffersUpdate && _facts?.Entry is { } entry)
        {
            UpdateRequested?.Invoke(entry.Id);
        }
    }

    private List<Guid>? Switched(LibraryEntry entry, List<Guid> chosen, VpkSet set)
    {
        if (chosen.Contains(set.Id))
        {
            return chosen.Count > 1 ? [.. chosen.Where(id => id != set.Id)] : null;
        }

        return TrustDecision.StateOf(_inspections.DecisionsFor(entry.PackageOf(set)), _worker.Inspector) == TrustState.Approved ? [set.Id, .. chosen] : null;
    }

    private static List<Guid>? First(List<Guid> chosen, VpkSet set) =>
        chosen.IndexOf(set.Id) > 0 ? [set.Id, .. chosen.Where(id => id != set.Id)] : null;

    private static VpkSet SetOf(LibraryEntry entry, FileTile tile) => entry.Sets.FirstOrDefault(set => entry.PackageOf(set) == tile.Package) ?? throw Gone();

    private static VpkSet SetOf(LibraryEntry entry, VariantRow variant) => entry.Sets.FirstOrDefault(set => set.Id == variant.SetId) ?? throw Gone();

    private static FailureException Gone() => new(new Failure(FailureCode.SetGone));

    private Task ChooseAsync(Func<LibraryEntry, List<Guid>, List<Guid>?> change)
    {
        if (_facts?.Entry?.Id is not { } entryId)
        {
            return Task.CompletedTask;
        }

        return ActAsync(async () =>
        {
            var (hadChosen, chosen) = await Task.Run(() =>
            {
                var entry = _library.Find(entryId) ?? throw new FailureException(new Failure(FailureCode.EntryGone));
                return (entry.Selection is not null, change(entry, [.. entry.Selection?.Sets.Select(set => set.Id) ?? []]));
            });
            if (chosen is null)
            {
                return;
            }

            await _select.ExecuteAsync(entryId, chosen, CancellationToken.None);
            _state.Refresh();
            if (!hadChosen)
            {
                await _activate.ExecuteAsync(entryId, null, CancellationToken.None);
            }
            else
            {
                await _state.Refreshing;
                if (_state.Snapshot.Facts.GetValueOrDefault(entryId)?.Chosen is not null)
                {
                    await _apply.RequestAsync();
                }
            }
        }, failure => Failure = failure);
    }

    private Task ActOnDownloadAsync(FileTile tile, Func<Task> act) => ActAsync(act, failure =>
    {
        Failure = null;
        _tiles.Refuse(tile.File!, failure);
    });

    private Task ActAsync(Func<Task> act, Action<string?> tell)
    {
        var (entryId, item) = (_entryId, _item);
        return Acting = RunAsync(Acting);

        async Task RunAsync(Task before)
        {
            await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            string? failure = null;
            try
            {
                await act();
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                ActionFailedLog(_logger, exception);
                failure = FailureTexts.Of(exception);
            }

            try
            {
                _state.Refresh();
                await _state.Refreshing;
                if (Shows(entryId, item))
                {
                    tell(failure);
                    await PaintAsync();
                }
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                ReadFailedLog(_logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo hacer lo que se pidió con un archivo del mod")]
    private static partial void ActionFailedLog(ILogger logger, Exception exception);
}
