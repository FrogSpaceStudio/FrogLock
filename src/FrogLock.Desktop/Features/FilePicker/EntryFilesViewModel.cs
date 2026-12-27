using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Updates;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class EntryFilesViewModel : ObservableObject
{
    private readonly ILibraryStore _library;
    private readonly UpdateChecks _updates;
    private readonly ReinstallEntry _reinstall;
    private readonly Overlays _overlays;
    private readonly AppState _state;
    private readonly ILogger<EntryFilesViewModel> _logger;
    private Guid? _entryId;

    private UpdateOffer? _known;

    public EntryFilesViewModel(ILibraryStore library, UpdateChecks updates, ReinstallEntry reinstall, Overlays overlays, AppState state,
        ILogger<EntryFilesViewModel> logger)
    {
        _library = library;
        _updates = updates;
        _reinstall = reinstall;
        _overlays = overlays;
        _state = state;
        _logger = logger;
        updates.Changed += () =>
        {
            if (_entryId is { } id && !ReferenceEquals(updates.For(id), _known))
            {
                CheckOutcome = null;
            }

            Follow(another: false);
            OffersChanged?.Invoke();
        };
    }

    public event Action? OffersChanged;

    [ObservableProperty]
    public partial string? UpdateText { get; private set; }

    [ObservableProperty]
    public partial string? CheckOutcome { get; private set; }

    [ObservableProperty]
    public partial string? Outcome { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckUpdatesCommand))]
    public partial bool IsProvided { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReviewUpdateCommand))]
    public partial bool CanReview { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReinstallCommand), nameof(CheckUpdatesCommand))]
    public partial bool IsBusy { get; private set; }

    public string? BadgeOf(LibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Staged is not null ? Strings.FilePicker_NewVersionDownloaded
            : _updates.For(entry.Id) is { IsAvailable: true } ? Strings.Common_UpdateAvailable
            : null;
    }

    public void Show(Guid? entryId)
    {
        var another = entryId != _entryId;
        if (another)
        {
            CheckOutcome = null;
            Outcome = null;
        }

        _entryId = entryId;
        Follow(another);
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckUpdatesAsync(CancellationToken cancellationToken)
    {
        if (_entryId is not { } id)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var offer = await _updates.CheckAsync(id, cancellationToken);
            if (_entryId == id)
            {
                _known = _updates.For(id);
                CheckOutcome = offer is { State: UpdateState.CouldNotCheck, Fallback: { } fallback }
                    ? Localized.Format(Strings.Update_CouldNotCheck, FailureTexts.Catalog(fallback))
                    : null;
            }

            Refresh();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            CheckFailedLog(_logger, exception);
            if (_entryId == id)
            {
                _known = _updates.For(id);
                CheckOutcome = Localized.Format(Strings.Update_CouldNotCheck, FailureTexts.Of(exception));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanCheck() => IsProvided && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanReview))]
    private void ReviewUpdate()
    {
        if (_entryId is { } id)
        {
            _overlays.Open(new UpdateReviewRoute(id));
        }
    }

    [RelayCommand(CanExecute = nameof(CanReinstall))]
    private async Task ReinstallAsync(CancellationToken cancellationToken)
    {
        if (_entryId is not { } id)
        {
            return;
        }

        IsBusy = true;
        string outcome;
        try
        {
            var result = await _reinstall.ExecuteAsync(id, cancellationToken);
            outcome = result.Outcome switch
            {
                ReinstallOutcome.Intact => Localized.Format(Strings.FilePicker_ReinstallCheckedFilesAllAre, result.Checked),
                ReinstallOutcome.Restored => Localized.Format(Strings.FilePicker_RestoredOfFilesFromThe, result.Repaired, result.Checked),
                ReinstallOutcome.Downloading => Strings.FilePicker_TheOriginalFileWasMissing,
                _ => Strings.FilePicker_TheOriginalFileOfThis,
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IsolationUnavailableException)
        {
            outcome = FailureTexts.Of(exception);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ReinstallFailedLog(_logger, exception);
            outcome = Strings.Library_CouldNotSave;
        }
        finally
        {
            IsBusy = false;
            _state.Refresh();
        }

        if (_entryId == id)
        {
            Outcome = outcome;
        }
    }

    private bool CanReinstall() => _entryId is not null && !IsBusy;

    private void Follow(bool another)
    {
        try
        {
            Refresh();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ReadFailedLog(_logger, exception);
            if (another)
            {
                (IsProvided, CanReview, UpdateText) = (false, false, null);
            }
        }
    }

    private void Refresh()
    {
        var entry = _entryId is { } id ? _library.Find(id) : null;
        IsProvided = entry?.Release is not null;
        var offer = entry is null ? null : _updates.For(entry.Id);
        CanReview = entry is not null && (entry.Staged is not null || offer is { IsAvailable: true });
        UpdateText = entry is not { Release: { } installed } ? null : UpdateTextOf(installed, entry.Staged, offer);
        ReinstallCommand.NotifyCanExecuteChanged();
    }

    private static string UpdateTextOf(InstalledRelease installed, StagedRelease? staged, UpdateOffer? offer)
    {
        var have = installed.Version ?? Strings.Common_Unnumbered;
        var when = offer is null ? "" : Localized.Format(Strings.FilePicker_CheckedOnAt, Formats.Date(offer.CheckedAt), Formats.Time(offer.CheckedAt));
        return (staged, offer) switch
        {
            ({ } ready, _) => Localized.Format(Strings.Common_VersionIsAlreadyDownloadedAnd, ready.Version ?? Strings.Common_New),
            (_, null) => Localized.Format(Strings.FilePicker_YouHaveVersionItHas, have),
            (_, { State: UpdateState.UpToDate }) => Localized.Format(Strings.FilePicker_UpToDateYouHave, have, when),
            (_, { State: UpdateState.NewVersion, Current: { } current }) =>
                Localized.Format(Strings.FilePicker_TheAuthorPublishedVersionWith, current.Version ?? Strings.Common_New, when),
            (_, { State: UpdateState.OfferChanged, Current: { } current }) =>
                Localized.Format(Strings.FilePicker_UpdateAvailableGameBananaOffersVersion, current.Version ?? Strings.Common_New, have, when),
            (_, { State: UpdateState.Withdrawn }) => Localized.Format(Strings.FilePicker_WithdrawnTheAuthorNoLonger, when),
            (_, { Fallback: { } fallback }) => Localized.Format(Strings.Update_CouldNotCheck, FailureTexts.Catalog(fallback)),
            _ => Localized.Format(Strings.FilePicker_YouHaveVersion, have),
        };
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo leer qué se sabe de las versiones del mod abierto")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo buscar si el mod tiene una versión nueva")]
    private static partial void CheckFailedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo reinstalar el mod")]
    private static partial void ReinstallFailedLog(ILogger logger, Exception exception);
}
