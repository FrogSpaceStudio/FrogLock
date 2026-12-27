using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Preview;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Explore;

public enum SoundState
{
    Idle,
    Loading,
    Playing,
    Paused,
    Failed,
}

public sealed class SoundPlayer(GetSoundSample samples, PrepareSound prepare, ISoundOutput output) : IDisposable
{
    private CatalogCard? _card;
    private SoundClip? _clip;
    private ISoundPlayback? _playback;

    private CancellationTokenSource? _turn;

    public async Task ToggleAsync(CatalogCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card == _card && _playback is { } playing)
        {
            if (card.Sound == SoundState.Playing)
            {
                playing.Pause();
                card.Sound = SoundState.Paused;
            }
            else
            {
                playing.Unpause();
                card.Sound = SoundState.Playing;
            }

            return;
        }

        if (card.Sound == SoundState.Loading)
        {
            Stop();
            return;
        }

        var heard = card == _card ? _clip : null;
        Stop();
        await PlayAsync(card, heard);
    }

    public void StopUnlessIn(IReadOnlyCollection<CatalogCard> cards)
    {
        if (_card is { } card && !cards.Contains(card))
        {
            Stop();
        }
    }

    public void Stop()
    {
        _turn?.Cancel();
        _turn = null;
        _playback?.Dispose();
        _playback = null;
        _clip = null;
        if (_card is { } card)
        {
            card.Sound = SoundState.Idle;
            card.SoundFailure = null;
        }

        _card = null;
    }

    public void Dispose() => Stop();

    private async Task PlayAsync(CatalogCard card, SoundClip? heard)
    {
        var turn = new CancellationTokenSource();
        (_card, _turn) = (card, turn);
        card.SoundFailure = null;
        card.Sound = SoundState.Loading;
        try
        {
            var clip = heard ?? await PrepareAsync(card.Item, turn.Token);
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var playback = await Task.Run(() => output.Play(clip, () => ended.TrySetResult()), CancellationToken.None);
            if (turn.IsCancellationRequested)
            {
                playback.Dispose();
                return;
            }

            (_clip, _playback) = (clip, playback);
            card.Sound = SoundState.Playing;
            _ = FinishAsync(ended.Task, card, turn);
        }
        catch (OperationCanceledException) when (turn.IsCancellationRequested)
        {
        }
        catch (FailureException exception)
        {
            Fail(card, turn, exception.Failure);
        }
        catch (CatalogUnavailableException)
        {
            Fail(card, turn, new Failure(FailureCode.SoundNotDownloaded));
        }
    }

    private async Task<SoundClip> PrepareAsync(CatalogItem item, CancellationToken cancellationToken)
    {
        if (prepare.Blocked() is { } blocked)
        {
            throw new FailureException(blocked);
        }

        var sample = await samples.ExecuteAsync(item, cancellationToken) ?? throw new FailureException(new Failure(FailureCode.SoundMissing));
        cancellationToken.ThrowIfCancellationRequested();
        var clip = await prepare.ExecuteAsync(sample, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return clip;
    }

    private async Task FinishAsync(Task ended, CatalogCard card, CancellationTokenSource turn)
    {
        await ended;
        if (!turn.IsCancellationRequested)
        {
            _playback?.Dispose();
            _playback = null;
            card.Sound = SoundState.Idle;
        }
    }

    private static void Fail(CatalogCard card, CancellationTokenSource turn, Failure failure)
    {
        if (!turn.IsCancellationRequested)
        {
            card.SoundFailure = FailureTexts.Of(failure);
            card.Sound = SoundState.Failed;
        }
    }
}
