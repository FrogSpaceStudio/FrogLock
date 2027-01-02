using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Activity;

public sealed class ActivityRow(Guid id, string title, StatusKind kind, string phase, string detail, string? actionText, IRelayCommand? action) : ObservableObject
{
    private bool _isAdviceOpen;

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

    public FailureNoticeModel? Notice { get; internal set; }

    public IRelayCommand? Remove { get; internal set; }

    public string? RemoveName { get; internal set; }

    public bool HasRemove => Remove is not null;

    public bool HasNotice => Notice is not null;

    public bool IsAdviceOpen
    {
        get => _isAdviceOpen;
        set => SetProperty(ref _isAdviceOpen, value);
    }

    public bool HasAction => Action is not null;

    public bool HasFigures => Figures is not null;

    public bool HasSubtitle => Subtitle is not null;

    public bool HasProgress => Progress is not null;

    public double ProgressValue => Progress ?? 0;

    public string AccessibleName => $"{Title}. {Phase}. {(Figures is null ? "" : Figures + ". ")}{Detail}".TrimEnd(' ', '.') + ".";

    private (string, StatusKind, string, string, string?, string?, string?, double?, ThumbnailSource?, bool, bool, string?, FailureNoticeModel?) Says =>
        (Title, Kind, Phase, Detail, ActionText, Figures, Subtitle, Progress, Thumbnail, IsDownload, IsSound, RemoveName, Notice);

    internal void Take(ActivityRow now)
    {
        if (Says == now.Says)
        {
            return;
        }

        if (!Equals(Notice, now.Notice))
        {
            IsAdviceOpen = false;
        }

        (Title, Kind, Phase, Detail, ActionText, Figures, Subtitle, Progress, Thumbnail, IsDownload, IsSound, RemoveName, Notice) = now.Says;
        (Action, Remove) = (now.Action, now.Remove);
        OnPropertyChanged(string.Empty);
    }
}
