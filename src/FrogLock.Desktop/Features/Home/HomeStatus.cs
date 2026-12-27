using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Features.Settings;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Home;

public sealed record WaitingItem(string Text, IRelayCommand Open);

public sealed partial class HomeStatus : ObservableObject
{
    private readonly GameContextViewModel _context;
    private readonly UpdateChecks _checks;
    private readonly AppUpdateState? _appUpdate;
    private readonly INavigator _navigator;

    public HomeStatus(GameContextViewModel context, UpdateChecks checks, INavigator navigator, AppUpdateState? appUpdate = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(checks);
        _context = context;
        _checks = checks;
        _navigator = navigator;
        _appUpdate = appUpdate;
        context.PropertyChanged += (_, _) => Read();
        checks.Changed += Read;
        if (appUpdate is not null)
        {
            appUpdate.PropertyChanged += OnAppUpdateChanged;
        }

        Read();
    }

    public bool IsReady { get; private set; }

    public string Title { get; private set; } = "";

    public string Profile { get; private set; } = "";

    public RichText Detail { get; private set; } = RichText.Empty;

    public IReadOnlyList<WaitingItem> Waiting { get; private set; } = [];

    public bool HasWaiting => Waiting.Count > 0;

    public string WaitingText => Waiting.Count switch
    {
        0 => "",
        1 => Strings.Home_OneWaiting,
        var count => Localized.Format(Strings.Home_Waiting, count),
    };

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    private void Read()
    {
        ReadGame();
        var waiting = ReadWaiting();
        if (!waiting.Select(row => row.Text).SequenceEqual(Waiting.Select(row => row.Text)))
        {
            Waiting = waiting;
        }

        if (!HasWaiting)
        {
            IsOpen = false;
        }

        OnPropertyChanged(string.Empty);
    }

    private void ReadGame()
    {
        var snapshot = _context.State?.Snapshot;
        if (_context.Installations?.Selected is null || snapshot?.Chosen is not { } chosen)
        {
            (IsReady, Title, Profile, Detail) = (false, _context.ProfileText, "", RichText.Empty);
            return;
        }

        IsReady = _context is { IsAllApplied: true, IsGameClosed: true, PlayReason: null };
        Title = IsReady ? Strings.Home_Ready
            : _context.StatusText ?? (_context.ShowsChanges ? Strings.Shell_ChangesNotApplied : _context.ApplyReason) ?? Strings.Common_NotChecked2;
        Profile = chosen.Name;
        Detail = ProfileTexts.State(chosen, snapshot, snapshot.ModCounts.GetValueOrDefault(chosen.Id));
    }

    private List<WaitingItem> ReadWaiting()
    {
        var waiting = new List<WaitingItem>();
        var snapshot = _context.State?.Snapshot;
        var updates = snapshot?.Entries.Count(entry => entry.Staged is not null || _checks.For(entry.Id) is { IsAvailable: true }) ?? 0;
        if (updates > 0)
        {
            waiting.Add(Row(updates == 1 ? Strings.Home_OneNewVersion : Localized.Format(Strings.Home_NewVersions, updates),
                () => _navigator.NavigateTo(new LibraryRoute())));
        }

        var attention = snapshot?.AttentionCount ?? 0;
        if (attention > 0)
        {
            waiting.Add(Row(attention == 1 ? Strings.Home_OneNeedsAttention : Localized.Format(Strings.Home_NeedAttention, attention),
                () => _navigator.NavigateTo(new ActivityRoute())));
        }

        if (_appUpdate is { HasUpdate: true, Available: { } release })
        {
            waiting.Add(Row(Localized.Format(Strings.Home_AppNewVersion, release.Version.Text), OpenAppUpdate));
        }

        return waiting;
    }

    private static WaitingItem Row(string text, Action open) => new(text, new RelayCommand(open));

    private void OpenAppUpdate() => OpenSettings.Version(_navigator);

    private void OnAppUpdateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppUpdateState.HasUpdate))
        {
            Read();
        }
    }
}
