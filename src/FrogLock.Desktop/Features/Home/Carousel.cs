using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FrogLock.Desktop.Features.Home;

[Flags]
[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Es el puntero del ratón, no un tipo.")]
public enum CarouselHold
{
    None = 0,

    Pointer = 1,

    Keyboard = 2,

    User = 4,

    Window = 8,

    Covered = 16,

    Download = 32,
}

public sealed partial class Carousel : ObservableObject
{
    public static readonly TimeSpan Each = TimeSpan.FromSeconds(6);

    private CarouselHold _holds;
    private TimeSpan _elapsed;
    private bool _isAutomatic = true;

    public int Count { get; private set; }

    public int Index { get; private set; }

    public double Progress => Count == 0 ? 0 : IsAutomatic ? _elapsed / Each : 1;

    public bool IsAutomatic
    {
        get => _isAutomatic;
        set
        {
            if (value != _isAutomatic)
            {
                Change(() => (_isAutomatic, _elapsed) = (value, TimeSpan.Zero));
            }
        }
    }

    public bool IsPaused => _holds.HasFlag(CarouselHold.User);

    public bool Moves => IsAutomatic && _holds == CarouselHold.None && Count >= 2;

    public void Show(int count, int index, bool keepsLine = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Math.Max(0, count - 1));
        Change(() =>
        {
            if ((index != Index && !keepsLine) || count < 2)
            {
                _elapsed = TimeSpan.Zero;
            }

            (Count, Index) = (count, index);
        });
    }

    public void Pick(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        Change(() => (Index, _elapsed) = (index, TimeSpan.Zero));
    }

    public void Advance(TimeSpan elapsed)
    {
        if (!Moves || elapsed <= TimeSpan.Zero)
        {
            return;
        }

        Change(() =>
        {
            if (elapsed >= Each - _elapsed)
            {
                (Index, _elapsed) = ((Index + 1) % Count, TimeSpan.Zero);
            }
            else
            {
                _elapsed += elapsed;
            }
        });
    }

    public void Hold(CarouselHold why, bool on) => Change(() => _holds = on ? _holds | why : _holds & ~why);

    public void TogglePause() => Hold(CarouselHold.User, !IsPaused);

    public void Restart() => Change(() => (Index, _elapsed) = (0, TimeSpan.Zero));

    private void Change(Action change)
    {
        var (count, index, progress, automatic, paused, moves) = (Count, Index, Progress, IsAutomatic, IsPaused, Moves);
        change();
        if (count != Count)
        {
            OnPropertyChanged(nameof(Count));
        }

        if (index != Index)
        {
            OnPropertyChanged(nameof(Index));
        }

        if (progress != Progress)
        {
            OnPropertyChanged(nameof(Progress));
        }

        if (automatic != IsAutomatic)
        {
            OnPropertyChanged(nameof(IsAutomatic));
        }

        if (paused != IsPaused)
        {
            OnPropertyChanged(nameof(IsPaused));
        }

        if (moves != Moves)
        {
            OnPropertyChanged(nameof(Moves));
        }
    }
}
