using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Activity;

public sealed class ActivityRow(Guid id, string title, StatusKind kind, string phase, string detail, string? actionText, IRelayCommand? action) : ObservableObject
{
    public Guid Id { get; } = id;

    public string Title { get; private set; } = title;

    public StatusKind Kind { get; private set; } = kind;

    public string Phase { get; private set; } = phase;

    public string Detail { get; private set; } = detail;

    public string? ActionText { get; private set; } = actionText;

    public IRelayCommand? Action { get; private set; } = action;

    public string? Figures { get; internal set; }

    public string? Subtitle { get; internal set; }

    public double? Progress { get; internal set; }

    public ThumbnailSource? Thumbnail { get; internal set; }

    public bool IsDownload { get; internal set; }

    public bool IsSound { get; internal set; }

    public bool ShowsArrow => IsDownload && !IsSound;

    public IRelayCommand? Remove { get; internal set; }

    public string? RemoveName { get; internal set; }

    public bool HasRemove => Remove is not null;

    public bool HasAction => Action is not null;

    public bool HasFigures => Figures is not null;

    public bool HasSubtitle => Subtitle is not null;

    public bool HasProgress => Progress is not null;

    public double ProgressValue => Progress ?? 0;

    public string AccessibleName => $"{Title}. {Phase}. {(Figures is null ? "" : Figures + ". ")}{Detail}".TrimEnd(' ', '.') + ".";

    private (string, StatusKind, string, string, string?, string?, string?, double?, ThumbnailSource?, bool, bool, string?) Says =>
        (Title, Kind, Phase, Detail, ActionText, Figures, Subtitle, Progress, Thumbnail, IsDownload, IsSound, RemoveName);

    internal void Take(ActivityRow now)
    {
        if (Says == now.Says)
        {
            return;
        }

        (Title, Kind, Phase, Detail, ActionText, Figures, Subtitle, Progress, Thumbnail, IsDownload, IsSound, RemoveName) = now.Says;
        (Action, Remove) = (now.Action, now.Remove);
        OnPropertyChanged(string.Empty);
    }
}
