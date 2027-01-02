using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.ModPage;

public sealed partial class GalleryView : UserControl
{
    private ModPageViewModel? _page;

    public GalleryView()
    {
        InitializeComponent();
        GalleryStrip.LayoutUpdated += (_, _) =>
        {
            if (KeyboardNavigation.GetTabOnceActiveElement(GalleryStrip) is Visual active && !active.IsEffectivelyVisible)
            {
                KeyboardNavigation.SetTabOnceActiveElement(GalleryStrip, null);
            }
        };
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Follow(DataContext as ModPageViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _page?.CloseVideo();
    }

    private void Follow(ModPageViewModel? page)
    {
        if (_page is { } before)
        {
            before.CloseVideo();
            before.PropertyChanged -= OnPageChanged;
            before.OpenVideoPage = null;
        }

        _page = page;
        if (page is not null)
        {
            page.PropertyChanged += OnPageChanged;
            page.OpenVideoPage = address => BrowserLink.OpenAsync(this, address);
        }
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModPageViewModel.PlayingVideo))
        {
            ShowPlayer();
        }
    }

    private void ShowPlayer()
    {
        var hadFocus = VideoHost.IsKeyboardFocusWithin;
        VideoHost.Child = null;
        if (_page is { PlayingVideo: { } video, VideoPlayer: { } player } page)
        {
            Control? shown = null;
            shown = player.Open(video, playback =>
            {
                if (VideoHost.Child == shown)
                {
                    page.OnPlayback(playback);
                }
            }, address => _ = BrowserLink.OpenAsync(this, address));
            AutomationProperties.SetName(shown, Strings.ModDetail_VideoPlayer);
            VideoHost.Child = shown;
            shown.Focus();
        }
        else if (hadFocus)
        {
            Dispatcher.UIThread.Post(() => (PlayVideoButton.IsEffectivelyVisible ? PlayVideoButton : WatchVideoButton).Focus(NavigationMethod.Tab),
                DispatcherPriority.Loaded);
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None } && _page is { PlayingVideo: not null } page)
        {
            page.CloseVideo();
            e.Handled = true;
        }
    }
}
