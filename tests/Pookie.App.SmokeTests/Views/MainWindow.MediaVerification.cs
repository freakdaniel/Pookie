using Pookie.Media;
#if WINDOWS
using Windows.Media.Control;
#endif

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySystemMediaAsync()
    {
        try
        {
            _queue.SetQueue(_likesState.Tracks[0]);
            _queue.State.SetRepeat(Pookie.App.Playback.RepeatMode.Context);
            await _playback.PlayAsync(_likesState.Tracks[0]);
            await WaitForLikedLayoutAsync(() => _playback.SystemMedia != null && _playbackState.AudioReady);
#if WINDOWS
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            GlobalSystemMediaTransportControlsSession? published = null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_runtime.Lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (published == null)
            {
                foreach (var candidate in manager.GetSessions())
                    if ((await candidate.TryGetMediaPropertiesAsync()).Title == _playbackState.CurrentTrack!.Title) { published = candidate; break; }
                if (published == null) await Task.Delay(100, timeout.Token);
            }
            var first = _playbackState.CurrentTrack!.Id;
            if (!await published.TryPauseAsync()) throw new InvalidOperationException("OS Pause failed.");
            await WaitForLikedLayoutAsync(() => _playbackState.Paused && !_playbackState.IsPlaying.Value);
            await _playback.HandleMediaCommandAsync(new(MediaAction.Pause));
            if (!_playbackState.Paused) throw new InvalidOperationException("Repeated Pause toggled back to Play.");
            if (!await published.TryPlayAsync()) throw new InvalidOperationException("OS Play failed.");
            await WaitForLikedLayoutAsync(() => !_playbackState.Paused && _playbackState.IsPlaying.Value);
            await _playback.HandleMediaCommandAsync(new(MediaAction.Play));
            if (_playbackState.Paused) throw new InvalidOperationException("Repeated Play toggled back to Pause.");
            if (!await published.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(3).Ticks))
                throw new InvalidOperationException("OS seek failed.");
            await WaitForLikedLayoutAsync(() => !_playback.Seeking && _playbackState.AudioPlayer!.Poll().Position >= 2.9);
            if (!await published.TrySkipNextAsync()) throw new InvalidOperationException("OS Next failed.");
            await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id != first && _playbackState.AudioReady);
            await VerifyPublishedTrackAsync();
            _playerControls.Expanded.SetOpen(true);
            _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var endedTrack = _playbackState.CurrentTrack!.Id;
                var duration = _playbackState.AudioPlayer!.Poll().Duration;
                await _playbackState.AudioPlayer.SeekAsync(Math.Max(0, duration - .15), _runtime.Lifetime.Token);
                await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id != endedTrack && _playbackState.AudioReady);
                await VerifyPublishedTrackAsync();
                if (_playerControls.Title.Value != _playbackState.CurrentTrack!.Title || _playerControls.Artist.Value != _playbackState.CurrentTrack.Author)
                    throw new InvalidOperationException("Auto-advance left stale player metadata.");
            }
            var beforeNext = _playbackState.CurrentTrack!.Id;
            if (!await published.TrySkipNextAsync()) throw new InvalidOperationException("OS Next after auto-advance failed.");
            await WaitForLikedLayoutAsync(() => _playbackState.CurrentTrack?.Id != beforeNext && _playbackState.AudioReady);
            await VerifyPublishedTrackAsync();
            _playerControls.Expanded.SetOpen(false);
            if (!await published.TryStopAsync()) throw new InvalidOperationException("OS Stop failed.");
            await WaitForLikedLayoutAsync(() => !_playbackState.AudioReady && !_playbackState.AudioPreparing && !_playbackState.IsPlaying.Value);
            if (!await published.TryPlayAsync()) throw new InvalidOperationException("OS resume from Stop failed.");
            await WaitForLikedLayoutAsync(() => _playbackState.AudioReady && _playbackState.IsPlaying.Value);

            async Task VerifyPublishedTrackAsync()
            {
                while (true)
                {
                    var metadata = await published.TryGetMediaPropertiesAsync();
                    if (metadata.Title == _playbackState.CurrentTrack!.Title && metadata.Artist == _playbackState.CurrentTrack.Author) return;
                    await Task.Delay(50, timeout.Token);
                }
            }
#else
            await _playback.HandleMediaCommandAsync(new(MediaAction.Pause));
            if (!_playbackState.Paused) throw new InvalidOperationException("System Pause did not reach the player.");
            await _playback.HandleMediaCommandAsync(new(MediaAction.Play));
            if (_playbackState.Paused) throw new InvalidOperationException("System Play did not reach the player.");
#endif
            await _playback.HandleMediaCommandAsync(new(MediaAction.Volume, .35));
            await _playback.HandleMediaCommandAsync(new(MediaAction.Shuffle, 1));
            if (_playerControls.Volume.Value != 35 || !_queue.Shuffle.Value) throw new InvalidOperationException("System Volume/Shuffle failed.");
            await _playback.HandleMediaCommandAsync(new(MediaAction.Stop));
            Console.WriteLine("MEDIA_UI_OK: system session controls real audio, auto-advance and OS Next keep metadata/player/fullscreen in sync, idempotent play/pause, seek, stop/resume and shutdown");
        }
        catch (Exception error)
        { Environment.ExitCode = 1; Console.Error.WriteLine("MEDIA_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }
}
