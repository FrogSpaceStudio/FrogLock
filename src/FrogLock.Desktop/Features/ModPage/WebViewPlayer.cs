using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using FrogLock.Core.Catalog;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModPage;

internal sealed partial class WebViewPlayer : IVideoPlayer
{
    private const string Referer = "https://github.com/FrogSpaceStudio/FrogLock";

    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

    private readonly string _folder;
    private readonly ILogger<WebViewPlayer> _logger;

    public WebViewPlayer(string folder, ILogger<WebViewPlayer> logger)
    {
        _folder = folder;
        _logger = logger;
        if (Directory.Exists(folder))
        {
            foreach (var left in Directory.GetDirectories(folder))
            {
                _ = DeleteAsync(left);
            }
        }
    }

    public bool IsAvailable => WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2).IsInstalled;

    public Control Open(YouTubeVideo video, Action<VideoPlayback> report, Action<Uri> leave) =>
        new Playback(this, video.Player, Path.Combine(_folder, Guid.NewGuid().ToString("N")), report, leave);

    private async Task DeleteAsync(string data)
    {
        for (var attempt = 0; attempt < 20 && Directory.Exists(data); attempt++)
        {
            try
            {
                await Task.Run(() => Directory.Delete(data, recursive: true)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == 19)
                {
                    NotDeletedLog(_logger, exception, data);
                }

                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo borrar lo que guardó un vídeo; se borra la próxima vez: {Data}")]
    private static partial void NotDeletedLog(ILogger logger, Exception exception, string data);

    private sealed class Playback : Decorator
    {
        private readonly WebViewPlayer _owner;
        private readonly string _data;
        private readonly Action<VideoPlayback> _report;
        private readonly DispatcherTimer _late;
        private IDisposable? _window;

        public Playback(WebViewPlayer owner, Uri player, string data, Action<VideoPlayback> report, Action<Uri> leave)
        {
            (_owner, _data, _report) = (owner, data, report);
            Focusable = true;
            var web = new NativeWebView();
            web.EnvironmentRequested += (_, e) =>
            {
                e.EnableDevTools = false;
                if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
                {
                    windows.UserDataFolder = data;
                    windows.IsInPrivateModeEnabled = true;
                    windows.ExperimentalOffscreen = true;
                    windows.AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required";
                }
            };
            web.WebResourceRequested += (_, e) =>
            {
                if (IsPlayer(e.Request.Uri))
                {
                    e.Request.Headers.TrySet("Referer", Referer);
                }
            };
            web.NavigationStarted += (_, e) =>
            {
                if (e.Request is { } address && !IsPlayer(address) && address.Scheme != "about")
                {
                    e.Cancel = true;
                    Leave(address);
                }
            };
            web.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                Leave(e.Request);
            };
            web.NavigationCompleted += (_, e) =>
            {
                if (e.Request is { } address && IsPlayer(address))
                {
                    Report(e.IsSuccess ? VideoPlayback.Opened : VideoPlayback.Failed);
                }
            };
            web.ProcessTerminated += (_, _) => Report(VideoPlayback.Failed);
            _late = new DispatcherTimer { Interval = _patience };
            _late.Tick += (_, _) => Report(VideoPlayback.Failed);
            web.Navigate(player);
            Child = web;

            bool IsPlayer(Uri address) => address.IsAbsoluteUri && address.GetLeftPart(UriPartial.Path) == player.GetLeftPart(UriPartial.Path);

            void Leave(Uri? address)
            {
                if (address is { IsAbsoluteUri: true } && address.Scheme == Uri.UriSchemeHttps)
                {
                    leave(address);
                }
            }
        }

        protected override void OnGotFocus(Avalonia.Input.FocusChangedEventArgs e)
        {
            base.OnGotFocus(e);
            if (e.Source == this)
            {
                Child?.Focus(e.NavigationMethod);
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _late.Start();
            _window = TopLevel.GetTopLevel(this)?.GetObservable(IsVisibleProperty).Subscribe(new Hidden(() => Report(VideoPlayback.Closed)));
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _late.Stop();
            _window?.Dispose();
            Child = null;
            _ = _owner.DeleteAsync(_data);
        }

        private void Report(VideoPlayback playback)
        {
            _late.Stop();
            _report(playback);
        }

        private sealed class Hidden(Action hidden) : IObserver<bool>
        {
            public void OnNext(bool value)
            {
                if (!value)
                {
                    hidden();
                }
            }

            public void OnCompleted()
            {
            }

            public void OnError(Exception error)
            {
            }
        }
    }
}
