using System.Diagnostics;
using FrogLock.Core.Common;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Activity;

public sealed class DownloadRate
{
    private static readonly TimeSpan _window = TimeSpan.FromSeconds(3);

    private readonly Dictionary<Guid, Queue<(long Timestamp, long Bytes)>> _samples = [];

    public void Sample(Guid operation, OperationProgress progress)
    {
        if (progress.Phase != OperationPhase.Downloading)
        {
            _samples.Remove(operation);
            return;
        }

        if (!_samples.TryGetValue(operation, out var samples))
        {
            samples = new Queue<(long, long)>();
            _samples.Add(operation, samples);
        }

        var now = Stopwatch.GetTimestamp();
        samples.Enqueue((now, progress.Completed));
        while (samples.Count > 2 && Stopwatch.GetElapsedTime(samples.Peek().Timestamp, now) > _window)
        {
            samples.Dequeue();
        }
    }

    public string Figures(Guid operation, OperationProgress progress)
    {
        var received = Localized.Format(Strings.Activity_Of, Formats.Size(progress.Completed), Formats.Size(progress.Total));
        if (!(_samples.TryGetValue(operation, out var samples) && samples.Count > 1
            && Stopwatch.GetElapsedTime(samples.Peek().Timestamp, samples.Last().Timestamp) is { TotalSeconds: >= 0.5 } elapsed))
        {
            return received;
        }

        var speed = (samples.Last().Bytes - samples.Peek().Bytes) / elapsed.TotalSeconds;
        var figures = Localized.Format(Strings.Activity_S, received, Formats.Size((long)speed));
        if (speed <= 0 || progress.Total <= progress.Completed)
        {
            return figures;
        }

        var left = TimeSpan.FromSeconds((progress.Total - progress.Completed) / speed);
        var remaining = left.TotalSeconds < 60
            ? Localized.Format(Strings.Activity_SecondsLeft, Math.Max(1, (int)Math.Ceiling(left.TotalSeconds)))
            : Localized.Format(Strings.Activity_MinutesLeft, (int)Math.Ceiling(left.TotalMinutes));
        return string.Join(" · ", figures, remaining);
    }
}
