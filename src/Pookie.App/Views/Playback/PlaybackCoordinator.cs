using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Hosting;
using Pookie.App.Playback;
using Pookie.App.Preview;
using Pookie.App.Storage;
using Pookie.Audio;
using Pookie.Discord;
using Pookie.Localization;
using Pookie.Logging;
using Pookie.SoundCloud;
using Serilog.Events;

namespace Pookie.App;

internal delegate Task PlayHandler(SoundCloudTrack track, int unavailableSkips = 0);
internal delegate void UpdateSystemMediaAction(AudioState? audio = null);

internal sealed partial class PlaybackCoordinator
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowSettings Options,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        PlaybackSessionState PlaybackState,
        CanvasPresentation Canvas,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SocialActions Social,
        Action RefreshLikedPlayback,
        Action<double> RefreshPlaybackPosition,
        Action InvalidateHome,
        Action RefreshHomeShortcuts,
        Action SaveConfiguration,
        Func<TrackDetailController> GetTrackDetails,
        Action RefreshPlayerTimeline,
        Action ShowCompactPlayerBar,
        Func<bool> ChatsClosing,
        Func<bool> ViewerOpen,
        Func<bool> VoiceActive);

    private readonly Dependencies Ui;

    internal PlaybackCoordinator(Dependencies dependencies) => Ui = dependencies;

    private bool advancing;
    private int consecutiveSkips;
    internal Func<long, string>? LocalAudioSource { get; set; }
    internal DispatcherTimer PollTimer { get; private set; } = null!;

    private void RememberPlayerTrack(SoundCloudTrack track)
    {
        if (!Ui.Options.Preferences.RestoreLastTrack || Ui.Identity.User is not { Id: > 0 } account) return;
        var snapshot = new LastPlayerTrack(account.Id, track.Id, track.Title, track.Duration, track.FullDuration,
            track.ArtworkUrl, track.PermalinkUrl, track.User?.Id ?? 0, track.Author, track.User?.PermalinkUrl, track.User?.AvatarUrl,
            track.Sharing, track.PublisherMetadata, track.PlaybackCount, track.MonetizationModel);
        if (Ui.Options.Preferences.LastTrack == snapshot) return;
        Ui.Options.Preferences = Ui.Options.Preferences with { LastTrack = snapshot };
        Ui.SaveConfiguration();
    }

    internal void RestoreLastPlayerTrack()
    {
        if (Ui.PlaybackState.CurrentTrack != null || !Ui.Options.Preferences.RestoreLastTrack || Ui.Identity.User is not { Id: > 0 } account ||
            Ui.Options.Preferences.LastTrack is not { Id: > 0 } saved || saved.AccountId != account.Id ||
            string.IsNullOrWhiteSpace(saved.Title) || !ValidDuration(saved.Duration) || !ValidDuration(saved.FullDuration)) return;
        static bool ValidDuration(double milliseconds) => milliseconds >= 0 && milliseconds < TimeSpan.MaxValue.TotalMilliseconds;
        var track = new SoundCloudTrack { Id = saved.Id, Title = saved.Title, Duration = saved.Duration, FullDuration = saved.FullDuration,
            Sharing = saved.Sharing, PublisherMetadata = saved.PublisherMetadata, PlaybackCount = saved.PlaybackCount, MonetizationModel = saved.MonetizationModel,
            ArtworkUrl = saved.ArtworkUrl, PermalinkUrl = saved.PermalinkUrl,
            User = new() { Id = saved.ArtistId, Username = saved.Artist, PermalinkUrl = saved.ArtistUrl, AvatarUrl = saved.AvatarUrl } };
        if (!Ui.Queue.State.CanPlay(track)) return;
        var entry = Ui.Queue.SelectPlaybackTrack(track);
        Ui.Queue.State.SetPreparation(entry.EntryId, PlaybackPreparation.Stopped, track);
        var generation = Ui.PlaybackState.Controller.Stop();
        PresentPlayerTrack(track, generation, prepareAudio: false);
        if (track.PlaybackCount == null && Ui.Runtime.Api.Session is { } session)
            Ui.Runtime.Run(() => RestorePlayCountAsync(track, entry.EntryId, generation, account.Id, session));
    }

    // Older settings omit the count. Fill it in without preparing the stream or restarting the player.
    private async Task RestorePlayCountAsync(SoundCloudTrack track, long entryId, long generation, long accountId, WebSession session)
    {
        SoundCloudTrack metadata;
        try { metadata = await Ui.Runtime.Api.GetTrackAsync(track.Id, Ui.Runtime.Lifetime.Token); }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            AppLog.For("Pookie.Playback").Debug(error, "Не удалось получить число прослушиваний трека {TrackId}", track.Id);
            return;
        }
        if (metadata.Id != track.Id || metadata.PlaybackCount is not { } count || Ui.Runtime.IsDisposed ||
            Ui.Runtime.Api.Session != session || Ui.Identity.User?.Id != accountId || Ui.PlaybackState.PlayGeneration != generation ||
            Ui.Queue.State.Current?.EntryId != entryId || Ui.Queue.State.Preparation != PlaybackPreparation.Stopped) return;

        var updated = track with { PlaybackCount = count };
        Ui.PlaybackState.CurrentTrack = updated;
        Ui.Queue.State.SetPreparation(entryId, PlaybackPreparation.Stopped, updated);
        Ui.Queue.RefreshQueue();
        RememberPlayerTrack(updated);
    }

    internal void PresentPlayerTrack(SoundCloudTrack track, long generation, bool prepareAudio)
    {
        if (Ui.PlaybackState.CurrentTrack?.Id == track.Id && string.Equals(track.Sharing, "public", StringComparison.OrdinalIgnoreCase))
            Ui.Canvas.StopCanvasPlayback();
        else Ui.Canvas.StopCanvas();
        Ui.PlaybackState.CurrentTrack = track;
        Ui.Social.RefreshPlayerRepostState();
        Ui.PlayerControls.Lyrics.BeginTrack(track);
        Ui.PlaybackState.Controller.Present(prepareAudio);
        Ui.PlaybackState.IsPlaying.Value = Ui.PlaybackState.Loading.Value = prepareAudio;
        Ui.RefreshPlayerTimeline();
        advancing = false;
        Ui.PlayerControls.Title.Value = track.Title; Ui.PlayerControls.Artist.Value = track.Author;
        Ui.RowState.LikedPlaybackPosition = 0;
        Ui.PlayerControls.CurrentTime.Value = "0:00"; Ui.PlayerControls.TotalTime.Value = TrackText.FormatTime(track.DurationSeconds);
        Ui.PlayerControls.Timeline.Buffer.Reset();
        Ui.PlayerControls.Expanded.Buffer.Reset();
        Ui.PlayerControls.Timeline.SetDuration(track.DurationSeconds, reset: true);
        var fullArtwork = Ui.Artwork.Loader.LibraryCoverCache.GetValueOrDefault(track.Id);
        var cachedArtwork = fullArtwork ?? Ui.Artwork.Loader.CoverCache.GetValueOrDefault(track.Id);
        Ui.Artwork.SetPlayerArtwork(cachedArtwork, generation, pending: cachedArtwork == null);
        Ui.ShowCompactPlayerBar();
        Ui.RefreshLikedPlayback(); Ui.Social.UpdateLikeState(); Ui.Queue.RefreshQueue();
        // An older compact-row thumbnail may be shown immediately, but must not
        // suppress loading the full-size cover used by fullscreen and cards.
        if (fullArtwork == null) Ui.Runtime.Run(() => Ui.Artwork.LoadArtworkAsync(track, generation));
        UpdateSystemMedia();
    }

    internal async Task PlayAsync(SoundCloudTrack track, int unavailableSkips = 0)
    {
        if (!Ui.Identity.CanUseWorkspace || !Ui.Queue.CheckPlaybackAccess(track)) return;
        if (Ui.PlaybackState.AudioPlayer == null) { Ui.Navigation.Status.Value = Ui.PlaybackState.AudioStatus.Value; return; }
        consecutiveSkips = unavailableSkips;
        var selectionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        CancelSeek();
        var generation = Ui.PlaybackState.Controller.Begin();

        // Selection is immediate; resolving and preparing audio must not hold back the UI.
        var queueEntry = Ui.Queue.SelectPlaybackTrack(track);
        Ui.Queue.State.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Preparing);
        PresentPlayerTrack(track, generation, prepareAudio: true);
        Ui.Runtime.Run(() => Ui.Queue.QueueLoader.EnsureAheadAsync());
        if (!LibraryItemRules.IsLibrary(Ui.Navigation.CurrentPage.Value)) Ui.Navigation.Status.Value = UiText.Get("playback.status.loadingStream");
        AppLog.For("Pookie.Playback").Debug("Выбор трека {TrackId}: обновление интерфейса {DurationMs:F1} мс",
            track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(selectionStarted).TotalMilliseconds);

        try
        {
            var prepared = await Ui.PlaybackState.Controller.PrepareAsync(generation, Ui.PlaybackState.AudioPlayer, track, LocalAudioSource,
                () => Ui.Options.Preferences.NormalizeVolume, () => Ui.Navigation.Status.Value = UiText.Get("drm.playback.preparing"));
            if (prepared == null || generation != Ui.PlaybackState.PlayGeneration || Ui.Runtime.IsDisposed) return;
            track = prepared.Track;
            var readyStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            Ui.PlaybackState.CurrentTrack = track;
            Ui.Social.RefreshPlayerRepostState();
            Ui.PlaybackState.UnavailableRecommendations.Remove(track.Id);
            BeginPlaybackHistory(queueEntry);
            Ui.PlayerControls.Lyrics.RefreshMetadata(track);
            Ui.Queue.State.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Ready, track);
            Ui.Queue.RefreshQueue();
            Ui.PlayerControls.Title.Value = track.Title; Ui.PlayerControls.Artist.Value = track.Author;
            Ui.Library.Catalog.Played(track);
            if (Ui.Navigation.CurrentPage.Value == Page.LibraryHistory) Ui.Library.RenderLibrarySection();
            Ui.RefreshHomeShortcuts();
            Ui.Library.RefreshOverviewSections();
            Ui.PlaybackState.Controller.ConfirmReady(Ui.PlaybackState.AudioPlayer);
            Ui.Canvas.RefreshCanvas();
            RememberPlayerTrack(track);
            if (Ui.GetTrackDetails().State?.Track.Id == track.Id)
            {
                Ui.GetTrackDetails().RenderTrackDetailHeader();
                Ui.GetTrackDetails().Comments.Render();
            }
            if (!LibraryItemRules.IsLibrary(Ui.Navigation.CurrentPage.Value))
                Ui.Navigation.Status.Value = Ui.Runtime.Demo ? UiText.Get("demo.audio.playing") : prepared.Transport == AudioTransport.WidevineHls
                    ? UiText.Get("playback.status.protectedStream") : UiText.Get("playback.status.fullStream");
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: обновление готового интерфейса {DurationMs:F1} мс",
                track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(readyStarted).TotalMilliseconds);
        }
        catch (Exception error)
        {
            // A superseded request must not reset the newly selected track or report its error.
            if (generation != Ui.PlaybackState.PlayGeneration || Ui.Runtime.IsDisposed) return;
            if (error is AudioDecodeException)
            {
                await ContinueAfterAudioFailureAsync(error);
                return;
            }
            Ui.Queue.State.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Failed);
            Ui.PlaybackState.Controller.Fail(); Ui.PlaybackState.IsPlaying.Value = false; Ui.RefreshLikedPlayback();
            if (RememberUnavailableRecommendation(track, error) && (Ui.Queue.State.Context?.Kind == PlaybackContextKind.Radio || queueEntry.Origin == PlaybackEntryOrigin.Recommendation))
            {
                await ContinueAfterUnavailableRecommendationAsync(generation, unavailableSkips);
                return;
            }
            throw;
        }
        finally
        {
            if (generation == Ui.PlaybackState.PlayGeneration && !Ui.Runtime.IsDisposed)
            {
                Ui.PlaybackState.Controller.FinishPreparation();
                Ui.PlaybackState.Loading.Value = false;
                if (!Ui.PlaybackState.AudioReady) Ui.PlaybackState.Presence?.Clear();
                UpdateSystemMedia();
            }
        }
    }

    private string DemoSource(long id)
    {
        var source = DemoAudio.Create(220 + id * 110);
        Ui.Runtime.AppLifetime.TrackDemoFile(source);
        return source;
    }

    internal Task ToggleAsync()
    {
        // An explicit transport action takes ownership from automatic video suspension.
        VideoMusicGeneration = null; VideoMusicPaused = false;
        if (Ui.PlaybackState.CurrentTrack == null)
        {
            if (Ui.Queue.State.Snapshot.CanNext) return Ui.Queue.SkipAsync(1);
            var first = Ui.LikesState.Tracks.FirstOrDefault(Ui.Queue.State.CanPlay);
            if (first == null) return Task.CompletedTask;
            Ui.Queue.SetQueue(first); return PlayAsync(first);
        }
        if (!Ui.PlaybackState.AudioPreparing && !Ui.PlaybackState.AudioReady) return PlayAsync(Ui.PlaybackState.CurrentTrack);
        SetPlaybackPaused(!Ui.PlaybackState.Paused);
        return Task.CompletedTask;
    }

    internal void SetPlaybackPaused(bool value)
    {
        Ui.PlaybackState.Controller.SetPaused(Ui.PlaybackState.AudioPlayer, value);
        Ui.PlaybackState.IsPlaying.Value = !Ui.PlaybackState.Paused;
        Ui.RefreshLikedPlayback();
        if (Ui.PlaybackState.Paused) Ui.PlaybackState.Presence?.Clear();
        UpdateSystemMedia();
    }

    private async Task ContinueAfterAudioFailureAsync(Exception error)
    {
        if (advancing || Ui.Runtime.IsDisposed) return;
        advancing = true;
        Ui.PlaybackState.Controller.Fail();
        Ui.PlaybackState.IsPlaying.Value = Ui.PlaybackState.Loading.Value = false;
        Ui.PlaybackState.Presence?.Clear();
        if (Ui.Queue.State.Current is { } entry)
            Ui.Queue.State.SetPreparation(entry.EntryId, PlaybackPreparation.Failed);
        Ui.RefreshLikedPlayback();
        Ui.Queue.RefreshQueue();
        AppLog.Failure("Pookie.Playback", $"Ошибка воспроизведения трека {Ui.PlaybackState.CurrentTrack?.Id}", error, LogEventLevel.Warning);
        Ui.Navigation.Status.Value = WindowFeedback.FriendlyError(error);
        if (consecutiveSkips >= 5 || Ui.Queue.State.Current == null || Ui.PlaybackState.Paused)
        {
            Ui.Queue.EndPlayback();
            return;
        }
        await Ui.Queue.SkipAsync(1, unavailableSkips: consecutiveSkips + 1);
    }

    internal void Poll()
    {
        Pookie.App.Platform.ImageClipboard.Pump();
        if (Ui.PlaybackState.AudioPlayer == null || Ui.PlaybackState.CurrentTrack == null || Ui.Runtime.IsDisposed || Ui.PlaybackState.AudioPreparing || !Ui.PlaybackState.AudioReady) return;
        Ui.Runtime.RunSync(() =>
        {
            AudioState state;
            try { state = Ui.PlaybackState.AudioPlayer.Poll(); }
            catch (InvalidOperationException error)
            {
                if (!Seeking && !SeekDragging && PendingSeek == null)
                    Ui.Runtime.Run(() => ContinueAfterAudioFailureAsync(error));
                return;
            }
            PollPlaybackHistory(state.Position, state.Playing && !state.Buffering && !Ui.PlaybackState.Paused && !SeekDragging && !Seeking && PendingSeek == null);
            UpdateSystemMedia(state);
            // Ended is reported once; advancing also covers subsequent polls
            // while queue pagination is resolving the next track.
            if (!state.Ended && !advancing && !state.Buffering)
                Ui.PlaybackState.Presence?.Update(new(Ui.PlaybackState.CurrentTrack.Title, Ui.PlaybackState.CurrentTrack.Author, Ui.PlaybackState.CurrentTrack.ArtworkUrl ?? Ui.PlaybackState.CurrentTrack.User?.AvatarUrl, Ui.PlaybackState.CurrentTrack.PermalinkUrl,
                    state.Position, state.Duration > 0 ? state.Duration : Ui.PlaybackState.CurrentTrack.DurationSeconds, state.Playing && !Ui.PlaybackState.Paused, Ui.PlaybackState.CurrentTrack.User?.PermalinkUrl));
            if (Ui.Runtime.Window.WindowState == WindowState.Minimized)
            {
                // Keep audio, queue advancement and listening history alive.
                // Presentation catches up from the next real snapshot on restore.
                if (state.Ended && !advancing) { advancing = true; Ui.Runtime.Run(() => Ui.Queue.SkipAsync(1,naturalEnd:true)); }
                return;
            }
            var seekPreview = SeekDragging || PendingSeek != null || Seeking;
            if (!seekPreview)
            {
                Ui.PlaybackState.Loading.Value = state.Buffering;
                Ui.PlayerControls.Timeline.Update(state, state.Duration > 0 ? state.Duration : Ui.PlaybackState.CurrentTrack.DurationSeconds, Ui.PlaybackState.Paused);
                Ui.PlayerControls.CurrentTime.Value = TrackText.FormatTime(state.Position);
                Ui.RefreshPlaybackPosition(state.Position);
                Ui.PlayerControls.Lyrics.Tick(state.Position, state.Playing && !state.Buffering);
            }
            Ui.PlayerControls.TotalTime.Value = TrackText.FormatTime(Ui.PlayerControls.Progress.Maximum);
            if (!seekPreview && (state.BufferedEnd > 0 || !state.Buffering))
            {
                Ui.PlayerControls.Timeline.Buffer.SetBuffer(state.BufferedStart, state.BufferedEnd, Ui.PlayerControls.Progress.Maximum);
                Ui.PlayerControls.Expanded.Buffer.SetBuffer(state.BufferedStart, state.BufferedEnd, Ui.PlayerControls.Progress.Maximum);
            }
            Ui.PlayerControls.Expanded.SyncTimeline();
            if (state.Ended && !advancing)
            {
                advancing = true;
                Ui.Runtime.Run(async () =>
                {
                    try { await Ui.Queue.SkipAsync(1, naturalEnd: true); }
                    catch { Ui.PlaybackState.IsPlaying.Value = false; throw; }
                });
            }
        });
    }

    internal void ConfigureMedia(AppRunOptions options)
    {
        EnableSystemMedia = options.SystemMediaSession;
    }

    internal void InitializeHistory()
    {
        PlaybackHistory = new(Ui.Runtime.Api, TimeProvider.System);
    }

    internal void Initialize()
    {
        LocalAudioSource = Ui.Runtime.Demo ? DemoSource : null;
        Ui.PlaybackState.Controller = new(Ui.Runtime.Api, new(Ui.Runtime.Api)
        {
            RegionalResolver = Ui.Runtime.RegionalPlayback,
            HasGoPlus = () => Ui.Identity.User?.HasGoPlus == true
        }, Ui.Runtime.Http, Ui.Runtime.DataPaths, Ui.Runtime.Lifetime.Token);
    }

    internal void InitializeAudio(AppRunOptions options)
    {
        if (options.AudioEnabled)
        {
            try
            {
                var native = new SoundFlowPlayer(options.SilentAudio, SoundCloudWebClient.IsPlaybackUri);
                Ui.PlaybackState.AudioPlayer = OperatingSystem.IsWindows() ? new WindowsPlayReadyAudioPlayer(
                    new WindowsAudioPlayer(native, () => Ui.Identity.BrowserSession), Ui.Runtime.Http, SoundCloudWebClient.IsMediaUri,
                    Path.Combine(new AppDataPaths().Cache, "PlayReady")) : native;
                Ui.PlaybackState.AudioStatus.Value = OperatingSystem.IsWindows() ? UiText.Get("audio.backend.playReady") : UiText.Get("audio.backend.soundFlow");
            }
            catch (Exception error) { AppLog.Failure("Pookie.Audio", "Не удалось запустить аудио", error); Ui.PlaybackState.AudioStatus.Value = error.Message; }
        }
        else Ui.PlaybackState.AudioStatus.Value = UiText.Get("audio.disabledForTesting");
        if (options.DiscordPresence)
        {
            try { Ui.PlaybackState.Presence = new PresenceService(); }
            catch (Exception error) when (error is InvalidOperationException or IOException)
            { AppLog.Failure("Pookie.Discord", "Discord Presence недоступен", error, LogEventLevel.Debug); }
        }
        Ui.PlaybackState.Presence?.Enabled = Ui.PlaybackState.DiscordEnabled.Value;
        ApplyMusicVolume();
    }

    internal void InitializeSeeking()
    {
        SeekTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(160));
        SeekTimer.Tick += FlushSeek;
    }

    internal void InitializePollTimer()
    {
        PollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(PlaybackTimeline.PollIntervalMs));
        PollTimer.Tick += Poll;
    }

    internal void DisposeSeeking()
    {
        CancelSeek();
        SeekTimer.Dispose();
    }

    internal void DisposeAudio()
    {
        VideoMusicFade.Stop();
        PollTimer.Dispose();
        Ui.PlaybackState.AudioPlayer?.Dispose();
        Ui.PlaybackState.Presence?.Dispose();
    }
}
