using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Localization;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Shell;

public sealed partial class IsolationState : ObservableObject
{
    private readonly RunIsolationSelfTest _selfTest;
    private readonly IInspectionStore _inspections;
    private readonly ILogger<IsolationState> _logger;

    public IsolationState(RunIsolationSelfTest selfTest, IInspectionStore inspections, OperationQueue operations, ILogger<IsolationState> logger)
    {
        _selfTest = selfTest;
        _inspections = inspections;
        _logger = logger;
        Status = inspections.LatestIsolationCheck();
        operations.Changed += _ => Dispatcher.UIThread.Post(Refresh);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAvailable), nameof(IsUnavailable), nameof(ImportBlockedReason))]
    public partial IsolationStatus? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImportBlockedReason))]
    public partial bool IsChecking { get; private set; }

    public bool IsAvailable => Status?.Availability == IsolationAvailability.Available;

    public bool IsUnavailable => Status?.Availability == IsolationAvailability.Unavailable;

    public string? ImportBlockedReason => Status?.Availability switch
    {
        IsolationAvailability.Available => null,
        IsolationAvailability.Unavailable => Strings.Shell_ImportIsTurnedOffIsolation,
        _ => IsChecking
            ? Strings.Shell_ImportIsWaitingForThe
            : Strings.Shell_ImportIsTurnedOffIsolationHas,
    };

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        IsChecking = true;
        try
        {
            var status = await Task.Run(() => _selfTest.ExecuteAsync(cancellationToken), cancellationToken);
            if (status.Availability == IsolationAvailability.Available)
            {
                IsolationAvailableLog(_logger, status.Mechanism);
            }
            else
            {
                IsolationUnavailableLog(_logger, status.FailedCheck, status.Reason);
            }
        }
        finally
        {
            IsChecking = false;
            Refresh();
        }
    }

    public void Refresh() => Status = _inspections.LatestIsolationCheck();

    [LoggerMessage(Level = LogLevel.Information, Message = "Aislamiento disponible: {Mechanism}")]
    private static partial void IsolationAvailableLog(ILogger logger, string mechanism);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Aislamiento no disponible. Comprobación {Check}: {Reason}")]
    private static partial void IsolationUnavailableLog(ILogger logger, IsolationCheck? check, string reason);
}
