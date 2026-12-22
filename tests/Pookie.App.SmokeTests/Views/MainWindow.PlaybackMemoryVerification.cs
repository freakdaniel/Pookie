using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.Audio;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyBackgroundPlaybackMemoryAsync()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("POOKIE_PLAYBACK_SOAK_SECONDS"), out var requested)
            ? Math.Clamp(requested, 40, 3600) : 120;
        var original = _playbackState.AudioPlayer;
        await using var audio = new SoundFlowPlayer(silent: true);
        var focus = new Window().Title("Pookie background playback memory probe").Fixed(240,120).Content(new Border());
        string? file = null;
        _playback.PollTimer.Stop(); _playbackState.AudioPlayer = audio;
        try
        {
            var transport = new ChatFixtureTransport();
            _runtime.Api.Session = new("chatfixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = transport;
            _identity.User = new() { Id = 42, Username = "Ты" }; _identity.SignedIn.Value = true;
            _options.Preferences = _options.Preferences with { ChatBackgroundRefresh = true, LyricsEnabled = true };
            const string url = "https://soundcloud.com/fixture/track";
            var track = new SoundCloudTrack { Id = 101, Title = "Фоновое воспроизведение", Duration = (seconds+30)*1000,
                PermalinkUrl = url, WaveformUrl = "https://wave.sndcdn.com/chat-track-fixture.json", User = new() { Id = 7, Username = "Pookie local PCM" } };
            var cover = ImageSource.FromBytes(ArtworkFixtureBitmap(500));
            _artwork.Loader.LibraryCoverCache[101] = cover; _chat.Page.Music.Remember(url, LibraryItem.FromTrack(track));
            _rows.WaveformRequests[track.WaveformUrl] = Task.FromResult<float[]?>(Enumerable.Range(0,300).Select(i => (float)(.2+.6*Math.Abs(Math.Sin(i*.2)))).ToArray());
            transport.AddIncoming(url);
            await _account.ShowWorkspaceAsync(); await _navigation.PageCoordinator.OpenAsync(Page.Chats); _chat.Page.Session.PollTimer.Stop();
            await _chat.Page.Data.SelectAsync(transport.Other);
            await WaitForLikedLayoutAsync(() => _chat.Page.Messages.Rows.Any(r => r.Attachments.Children.OfType<ChatMusicView>().Any(v => v.Item?.Track?.Id == 101)));
            var card = _chat.Page.Messages.Rows.SelectMany(r => r.Attachments.Children.OfType<ChatMusicView>()).First(v => v.Item?.Track?.Id == 101);
            // Use the selected card's production queue policy and the real
            // player/poll/render paths. Only stream resolution is replaced by
            // a local WAV; the native null output never plays sound to the user.
            _queue.StartQueueContext(new(card.Group.Key, "Чат с "+card.Group.Name, "Сейчас играет из чата"), [track], track, 0);
            _playbackState.CurrentTrack = track; _playerControls.Lyrics.BeginTrack(track);
            _playerControls.Title.Value = track.Title; _playerControls.Artist.Value = track.Author;
            _playbackState.Controller.Restore(new(Ready: true, Preparing: false, Paused: false));
            _playbackState.IsPlaying.Value = true; _playerControls.PlayerVisible.Value = true;
            _artwork.SetPlayerArtwork(cover, _playbackState.PlayGeneration); _likes.RefreshLikedPlayback(); _queue.RefreshQueue();
            file = await Task.Run(() => Preview.DemoAudio.Create(220, seconds+30));
            await audio.PlayAsync(new(file, AudioTransport.File, seconds+30));
            _playback.PollTimer.Start(); _chat.Page.Session.PollTimer.Start();
            _playerControls.Expanded.SetOpen(true);
            await WaitForLikedLayoutAsync(() => !_playerControls.Expanded.Animation.IsRunning && !_identity.Workspace.IsVisible);
            if (_navigation.CurrentPage.Value != Page.Chats || _playbackState.CurrentTrack?.Id != track.Id || !_playbackState.AudioReady)
                throw new InvalidOperationException("The soak did not start from a selected chat track.");
            focus.Show(Window); focus.Activate();
            await WaitForLikedLayoutAsync(() => !Window.IsActive);
            var watch = Stopwatch.StartNew();
            for (var phase = 0; phase < 4; phase++)
            {
                if (phase == 1) _playerControls.Expanded.TogglePanel(PlayerPanel.Queue);
                if (phase == 2)
                {
                    _playerControls.Expanded.TogglePanel(PlayerPanel.Lyrics);
                    _playerControls.Lyrics.CancelRequest();
                    _playerControls.Lyrics.Apply(new(LyricsStatus.Synced, new LyricsFixtureProvider().Record.ToDocument()));
                }
                if (phase == 3) Window.Minimize();
                await Task.Delay(3000,_runtime.Lifetime.Token);
                var baseline = PlaybackMemorySample(watch.Elapsed.TotalSeconds,phase);
                var until = TimeSpan.FromSeconds((phase+1)*seconds/4d);
                while (watch.Elapsed < until)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(5, Math.Max(.1,(until-watch.Elapsed).TotalSeconds))),_runtime.Lifetime.Token);
                    var reading = PlaybackMemorySample(watch.Elapsed.TotalSeconds,phase);
                    if (reading.Gpu is { } gpu && baseline.Gpu is { } start && gpu-start > 64L*1024*1024)
                        throw new InvalidOperationException($"Background playback GPU memory grew by {(gpu-start)/1048576d:F1} MiB in phase {phase}.");
                    if (reading.Managed-baseline.Managed > 32L*1024*1024)
                        throw new InvalidOperationException("Background playback retains an increasing managed heap.");
                    if (!audio.Poll().Playing || _navigation.CurrentPage.Value != Page.Chats || !_playerControls.Expanded.IsOpen)
                        throw new InvalidOperationException("Background playback stopped or left the tested scenario.");
                }
            }
            Window.Restore(); focus.Close(); Window.Activate();
            await WaitForLikedLayoutAsync(() => Window.IsActive && _playerControls.Expanded.Host.IsVisible);
            CaptureUiPreview("playback-memory-after-soak");
            Console.WriteLine($"PLAYBACK_MEMORY_OK: wall_seconds={watch.Elapsed.TotalSeconds:F0}; native silent PCM; chat track; expanded player; inactive window; queue; synced lyrics; minimized");
        }
        catch (Exception error) { VerificationFailure = error; Console.Error.WriteLine(error); }
        finally
        {
            _playback.PollTimer.Stop(); focus.Close(); await audio.StopAsync(); _playbackState.AudioPlayer = original;
            if (file != null) File.Delete(file);
            Window.Close();
        }
    }

    private static (long? Gpu,long Managed) PlaybackMemorySample(double seconds,int phase)
    {
        var gpu = ReadGpuAllocationBytes();
        var heap = GC.GetTotalMemory(forceFullCollection:true);
        var resources = RenderResourceMetrics.Snapshot();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"PLAYBACK_MEMORY: second={seconds:F0}; phase={phase}; gpu_mib={gpu/1048576d:F1}; managed_mib={heap/1048576d:F1}; rss_mib={process.WorkingSet64/1048576d:F1}; text_mib={resources.TextCacheBytes/1048576d:F1}; scratch_mib={(resources.ScratchActiveBytes+resources.ScratchPooledBytes)/1048576d:F1}; native_images={resources.NativeImageRealizationCount}");
        return (gpu,heap);
    }
}
