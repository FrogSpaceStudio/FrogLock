using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using FrogLock.Setup.Localization;

namespace FrogLock.Setup.Wizard;

internal sealed class SetupViewModel : INotifyPropertyChanged
{
    private readonly SetupContext _context;
    private readonly Action<string> _launch;
    private Language _language;
    private SetupScreen _screen;
    private SetupAction _running;
    private SetupOption? _selected;
    private string? _installed;
    private AppliedModsCheck? _mods;
    private bool _unpacking;
    private int _done;
    private int _total;
    private IReadOnlyList<string> _kept = [];
    private string _failure = "";

    public SetupViewModel(SetupContext context, Language language, Action<string> launch)
    {
        _context = context;
        _launch = launch;
        _language = language;
        T = new Texts(language.Culture);
        _installed = context.Installation.RecordedVersion();
        Options = BuildOptions();
        _selected = FirstOption;
        if (context.StartupFailure is { } failure)
        {
            _failure = T.Refusal(failure.Reason, failure.Arguments);
            _screen = SetupScreen.Failed;
        }
        else if (context.StartWithUninstall && _installed is not null)
        {
            ShowConfirm();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? CloseRequested;

    public Texts T { get; private set; }

    public IReadOnlyList<Language> Languages { get; } = Texts.Languages;

    public Language SelectedLanguage
    {
        get => _language;
        set
        {
            if (value is null || value == _language)
            {
                return;
            }

            _language = value;
            T = new Texts(value.Culture);
            CultureInfo.CurrentUICulture = value.Culture;
            var action = _selected?.Action;
            Options = BuildOptions();
            _selected = Options.FirstOrDefault(option => option.Action == action) ?? FirstOption;
            Changed();
        }
    }

    public SetupScreen Screen
    {
        get => _screen;
        private set
        {
            _screen = value;
            Changed();
        }
    }

    public bool IsHome => _screen == SetupScreen.Home;

    public bool IsConfirm => _screen == SetupScreen.Confirm;

    public bool IsWorking => _screen == SetupScreen.Working;

    public bool IsDone => _screen == SetupScreen.Done;

    public bool IsFailed => _screen == SetupScreen.Failed;

    public bool CanChangeLanguage => !IsWorking;

    public Task Running { get; private set; } = Task.CompletedTask;

    public string InstalledText => _installed ?? T.Get("NotInstalled");

    public string PackageText => _context.Package is null ? T.Get("NoPackage") : _context.PackageVersion;

    public string FolderText => _context.Installation.Root.Replace("\\", "\\\u200B", StringComparison.Ordinal);

    public IReadOnlyList<SetupOption> Options { get; private set; }

    public SetupOption? SelectedOption
    {
        get => _selected;
        set
        {
            if (value is not null && value != _selected)
            {
                _selected = value;
                Changed();
            }
        }
    }

    public string Heading => (_context.Package, _installed, FirstOption?.Action) switch
    {
        (null, null, _) => T.Get("HeadingNotInstalled"),
        (null, { } installed, _) => T.Format("HeadingInstalled", installed),
        (_, _, SetupAction.Install) => T.Format("HeadingInstall", _context.PackageVersion),
        (_, _, SetupAction.Repair) => T.Format("HeadingRepair", _context.PackageVersion),
        (_, _, SetupAction.Downgrade) => T.Format("HeadingDowngrade", _context.PackageVersion),
        _ => T.Format("HeadingUpdate", _context.PackageVersion),
    };

    public bool ShowNoPackageNote => _context.Package is null;

    public bool CanProceed => _selected is not null;

    public bool AsksForConsent => _selected?.Action == SetupAction.Install;

    public string ProceedLabel => AsksForConsent ? T.Get("ActionAcceptInstall") : _selected?.Title ?? "";

    public string ConfirmBody => T.Format("ConfirmBody", _context.DataRoot);

    public bool HasMods => _mods?.Found.Count > 0;

    public bool ModsUnknown => _mods is { Complete: false } && !HasMods;

    public IReadOnlyList<string> ModsLines => _mods?.Found.Select(game => game.Files == 1
        ? T.Format("ModsFile", game.Root)
        : T.Format("ModsFiles", game.Files, game.Root)).ToList() ?? [];

    public string UninstallLabel => HasMods ? T.UninstallAnyway : T.ActionUninstall;

    public bool CanOpenFrogLock => (HasMods || ModsUnknown) && File.Exists(_context.Installation.Executable);

    public string WorkHeading => _running switch
    {
        SetupAction.Repair => T.Get("ProgressRepair"),
        SetupAction.Update => T.Format("ProgressUpdate", _context.PackageVersion),
        SetupAction.Uninstall => T.Get("ProgressUninstall"),
        _ => T.Format("ProgressInstall", _context.PackageVersion),
    };

    public string WorkDetail => T.Get(_unpacking ? "ProgressUnpacking" : _running == SetupAction.Uninstall ? "ProgressRemoving" : "ProgressCopying");

    public double ProgressPercent => _total == 0 ? 0 : 100.0 * _done / _total;

    public string ProgressCount => _total == 0 ? "" : T.Format("ProgressCount", _done, _total);

    public string DoneHeading => _running switch
    {
        SetupAction.Repair => T.Get("DoneRepair"),
        SetupAction.Update => T.Format("DoneUpdate", _context.PackageVersion),
        SetupAction.Uninstall => T.Get("DoneUninstall"),
        _ => T.Format("DoneInstall", _context.PackageVersion),
    };

    public string DoneBody => _running switch
    {
        SetupAction.Repair => T.Get("DoneRepairBody"),
        SetupAction.Update => T.Get("DoneUpdateBody"),
        SetupAction.Uninstall => T.Format("DoneUninstallBody", _context.DataRoot),
        _ => T.Get("DoneInstallBody"),
    };

    public string DoneNote
    {
        get
        {
            if (_running != SetupAction.Uninstall)
            {
                return "";
            }

            var notes = new List<string>();
            if (_kept is [var first, ..])
            {
                notes.Add(T.Format("DoneKept", _kept.Count, first));
            }

            if (_context.CopyLeftIn is { } copy)
            {
                notes.Add(T.Format("DoneCopy", copy));
            }

            return string.Join(" ", notes);
        }
    }

    public bool HasDoneNote => DoneNote.Length > 0;

    public bool DoneCanOpen => _running != SetupAction.Uninstall;

    public bool DoneCannotOpen => !DoneCanOpen;

    public string FailedBody => _failure;

    public bool CanRetry => _context.StartupFailure is null;

    public void Proceed()
    {
        if (_selected is null)
        {
            return;
        }

        if (_selected.Action == SetupAction.Uninstall)
        {
            ShowConfirm();
        }
        else
        {
            Start(_selected.Action);
        }
    }

    public void ShowConfirm()
    {
        _mods = AppliedMods.Find(_context.DataRoot);
        Screen = SetupScreen.Confirm;
    }

    public void Uninstall() => Start(SetupAction.Uninstall);

    public void Back()
    {
        Refresh();
        Screen = SetupScreen.Home;
    }

    public void Retry()
    {
        if (_running == SetupAction.Uninstall)
        {
            ShowConfirm();
        }
        else
        {
            Start(_running);
        }
    }

    public void OpenFrogLock() => _launch(_context.Installation.Executable);

    public void OpenFrogLockAndClose()
    {
        OpenFrogLock();
        CloseWindow();
    }

    public void CloseWindow() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void Start(SetupAction action)
    {
        if (IsWorking)
        {
            return;
        }

        _running = action;
        _unpacking = false;
        _done = 0;
        _total = 0;
        Screen = SetupScreen.Working;
        var progress = new Progress<(bool Unpacking, int Done, int Total)>(step =>
        {
            (_unpacking, _done, _total) = step;
            Changed();
        });
        Running = RunAsync(action, progress);
    }

    private async Task RunAsync(SetupAction action, IProgress<(bool Unpacking, int Done, int Total)> progress)
    {
        var installation = _context.Installation;
        try
        {
            if (action == SetupAction.Uninstall)
            {
                _kept = await Task.Run(() => Installer.Uninstall(installation, (done, total) => progress.Report((false, done, total))));
            }
            else
            {
                var package = _context.Package ?? throw new InvalidOperationException("Sin paquete no se ofrece instalar.");
                await Task.Run(() =>
                {
                    var folder = package.Prepare((done, total) => progress.Report((true, done, total)));
                    Installer.Install(folder, installation, _context.PackageVersion, (done, total) => progress.Report((false, done, total)));
                    if (action == SetupAction.Install)
                    {
                        SetupConsent.Save(_context.DataRoot);
                    }
                });
            }

            Refresh();
            Screen = SetupScreen.Done;
        }
        catch (SetupRefusedException refused)
        {
            Fail(refused.Reason == Refusal.None ? refused.Message : T.Refusal(refused.Reason, refused.Arguments));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or COMException)
        {
            Fail(T.Format("Interrupted", exception.Message));
        }
    }

    private void Fail(string message)
    {
        Refresh();
        _failure = message;
        Screen = SetupScreen.Failed;
    }

    private void Refresh()
    {
        _installed = _context.Installation.RecordedVersion();
        var action = _selected?.Action;
        Options = BuildOptions();
        _selected = Options.FirstOrDefault(option => option.Action == action) ?? FirstOption;
    }

    private List<SetupOption> BuildOptions()
    {
        var options = new List<SetupOption>();
        if (_context.Package is not null)
        {
            var package = _context.PackageVersion;
            var order = _installed is null ? (int?)null : ReleaseVersion.Compare(package, _installed);
            options.Add(order switch
            {
                null when _installed is null => new(SetupAction.Install, T.Get("ActionInstall"), T.Get("DescribeInstall")),
                0 => new(SetupAction.Repair, T.Get("ActionRepair"), T.Get("DescribeRepair")),
                < 0 => new(SetupAction.Downgrade, T.Format("ActionDowngrade", package), T.Format("DescribeDowngrade", _installed!, package)),
                _ => new(SetupAction.Update, T.Get("ActionUpdate"), T.Format("DescribeUpdate", _installed!, package)),
            });
        }

        if (_installed is not null)
        {
            options.Add(new(SetupAction.Uninstall, T.Get("ActionUninstall"), T.Get("DescribeUninstall")));
        }

        return options;
    }

    private SetupOption? FirstOption => Options.Count > 0 ? Options[0] : null;

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

internal sealed record SetupOption(SetupAction Action, string Title, string Description)
{
    public bool IsInstall => Action is SetupAction.Install or SetupAction.Downgrade;

    public bool IsRepair => Action == SetupAction.Repair;

    public bool IsUpdate => Action == SetupAction.Update;

    public bool IsUninstall => Action == SetupAction.Uninstall;
}

internal enum SetupAction
{
    Install,
    Repair,
    Update,
    Downgrade,
    Uninstall,
}

internal enum SetupScreen
{
    Home,
    Confirm,
    Working,
    Done,
    Failed,
}

internal sealed record SetupContext(
    Installation Installation,
    PackageSource? Package,
    string PackageVersion,
    string DataRoot,
    bool StartWithUninstall = false,
    string? CopyLeftIn = null,
    SetupRefusedException? StartupFailure = null);
