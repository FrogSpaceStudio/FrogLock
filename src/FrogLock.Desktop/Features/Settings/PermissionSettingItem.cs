using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Installations;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Settings;

public abstract partial class PermissionSettingItem(SettingsSection section, string title, string keywords, string withdrawn)
    : SettingItem(section, title, "", keywords)
{
    private bool _deciding;
    private bool _lastRead;

    public abstract bool IsAllowed { get; }

    public override bool IsMorePinned => !IsAllowed;

    public virtual string? Hosts => null;

    [ObservableProperty]
    public partial string? Note { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    public void Refresh()
    {
        (Line, More) = Describe();
        if (IsAllowed)
        {
            Note = null;
        }

        if (IsAllowed != _lastRead)
        {
            _lastRead = IsAllowed;
            Failure = null;
        }

        OnPropertyChanged(nameof(IsAllowed));
        OnPropertyChanged(nameof(IsMorePinned));
        OnPropertyChanged(nameof(ShowsMore));
        OnPropertyChanged(nameof(CanFoldMore));
    }

    internal void ForgetFailure() => Failure = null;

    protected abstract (string Line, string More) Describe();

    protected abstract Task DecideAsync(bool allowed);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleAsync()
    {
        if (_deciding)
        {
            OnPropertyChanged(nameof(IsAllowed));
            return;
        }

        _deciding = true;
        var allowed = !IsAllowed;
        Failure = null;
        try
        {
            await DecideAsync(allowed);
            Note = allowed ? null : withdrawn;
        }
        catch (Exception exception) when (IsAllowed != allowed
            && exception is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
        {
            Failure = Localized.Format(Strings.Settings_CouldNotSave, Title, FailureTexts.Of(exception));
        }
        finally
        {
            _deciding = false;
            Refresh();
        }
    }
}

public sealed class GamePermissionSettingItem : PermissionSettingItem
{
    private readonly Func<RealInstallationWrites?> _permission;
    private readonly Func<bool, Task> _decide;
    private readonly string _notAllowed;
    private readonly string _grants;

    public GamePermissionSettingItem(string title, string keywords, string grants, string notAllowed, string withdrawn,
        Func<RealInstallationWrites?> permission, Func<bool, Task> decide)
        : base(SettingsSection.Game, title, $"{keywords} {notAllowed} {Localized.Format(Strings.Settings_AllowedOn, "")}", withdrawn)
    {
        _permission = permission;
        _decide = decide;
        _notAllowed = notAllowed;
        _grants = grants;
        Refresh();
    }

    public override bool IsAllowed => _permission() is not null;

    protected override (string Line, string More) Describe() =>
        (_permission() is { } given ? Localized.Format(Strings.Settings_AllowedOn, Formats.LongDate(given.GrantedAt)) : _notAllowed, _grants);

    protected override Task DecideAsync(bool allowed) => _decide(allowed);
}
