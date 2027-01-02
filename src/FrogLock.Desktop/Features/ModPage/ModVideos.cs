using Avalonia.Controls;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.ModPage;

public enum VideoPlayback
{
    Opened,

    Failed,

    Closed,
}

public interface IVideoPlayer
{
    bool IsAvailable { get; }

    Control Open(YouTubeVideo video, Action<VideoPlayback> report, Action<Uri> leave);
}

public sealed class ModVideos(RequestThumbnail covers, IVideoPlayer? player, Func<Failure?> blocked)
{
    public IVideoPlayer? Player { get; } = player;

    public Failure? Blocked() => blocked();

    public ThumbnailSource Cover(YouTubeVideo video, bool blur)
    {
        ArgumentNullException.ThrowIfNull(video);
        return new(covers, video.Cover, ThumbnailSpec.Card with { Blur = blur });
    }
}
