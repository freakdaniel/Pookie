using System.Globalization;
using Pookie.App.Playback;
using Pookie.Audio;
using Pookie.Logging;
using Pookie.Media;
using Serilog.Events;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{
    internal bool EnableSystemMedia { get; private set; }

    internal IMediaSession? SystemMedia { get; private set; }

    private Task? systemMediaInitialization;
    private long systemMediaGeneration;

    internal async Task InitializeSystemMediaAsync()
    {
        while (systemMediaInitialization is { IsCompleted: false } pending) await pending;
        if (Ui.Runtime.IsDisposed || !EnableSystemMedia || !Ui.Options.Preferences.SystemMediaEnabled || Ui.PlaybackState.AudioPlayer == null || SystemMedia != null) return;
        var task = CreateSystemMediaAsync(++systemMediaGeneration);
        systemMediaInitialization = task;
        try { await task; }
        finally { if (systemMediaInitialization == task) systemMediaInitialization = null; }
    }

    private async Task CreateSystemMediaAsync(long generation)
    {
        var dispatcher = Aprillz.MewUI.Application.Current.Dispatcher;
        try
        {
            var session = await MediaSession.CreateAsync(action =>
                { if (!Ui.Runtime.IsDisposed) dispatcher?.BeginInvoke(() => { if (!Ui.Runtime.IsDisposed) action(); }); });
            if (Ui.Runtime.IsDisposed || generation != systemMediaGeneration || !EnableSystemMedia || !Ui.Options.Preferences.SystemMediaEnabled)
            { session.Dispose(); return; }
            SystemMedia = session;
            session.Command += command =>
            {
                if (Ui.Runtime.IsDisposed) return;
                dispatcher?.BeginInvoke(() =>
                { if (!Ui.Runtime.IsDisposed && SystemMedia == session) Ui.Runtime.Run(() => HandleMediaCommandAsync(command)); });
            };
            UpdateSystemMedia();
            AppLog.For("Pookie.Media").Debug("Системная медиасессия подключена");
        }
        catch (Exception error)
        { AppLog.Failure("Pookie.Media", "Системная медиасессия недоступна", error, LogEventLevel.Warning); }
    }

    internal void UpdateSystemMedia(AudioState? audio = null)
    {
        if (SystemMedia == null || Ui.Runtime.IsDisposed || !Ui.Options.Preferences.SystemMediaEnabled) return;
        try
        {
            if (Ui.PlaybackState.CurrentTrack == null) { SystemMedia.Clear(); return; }
            var duration = Math.Max(0, audio?.Duration > 0 ? audio.Duration : Ui.PlaybackState.CurrentTrack.DurationSeconds);
            var position = Math.Clamp(audio?.Position ?? Ui.PlayerControls.Progress.Value, 0, duration);
            var state = !Ui.PlaybackState.AudioReady && !Ui.PlaybackState.AudioPreparing ? (Ui.PlaybackState.Paused ? MediaPlayback.Paused : MediaPlayback.Stopped) :
                Ui.PlaybackState.AudioPreparing || audio?.Buffering == true ? MediaPlayback.Loading :
                (audio?.Playing ?? !Ui.PlaybackState.Paused) ? MediaPlayback.Playing : MediaPlayback.Paused;
            SystemMedia.Update(new(Ui.PlaybackState.CurrentTrack.Id.ToString(CultureInfo.InvariantCulture), Ui.PlaybackState.CurrentTrack.Title, Ui.PlaybackState.CurrentTrack.Author,
                Ui.PlaybackState.CurrentTrack.ArtworkUrl ?? Ui.PlaybackState.CurrentTrack.User?.AvatarUrl, Ui.PlaybackState.CurrentTrack.PermalinkUrl, position, duration, state,
                Ui.PlaybackState.AudioReady && !Ui.PlaybackState.AudioPreparing && duration > 0, Ui.Queue.State.Snapshot.CanNext, Ui.Queue.State.Snapshot.CanPrevious,
                Ui.PlayerControls.Volume.Value / 100, Ui.Queue.Shuffle.Value));
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.Media", "Не удалось обновить системную медиасессию", error, LogEventLevel.Warning);
            DisposeSystemMedia();
        }
    }

    internal Task HandleMediaCommandAsync(MediaCommand command)
    {
        if (Ui.Runtime.IsDisposed || !Ui.Options.Preferences.SystemMediaEnabled) return Task.CompletedTask;
        if (command.Action == MediaAction.Raise) { Ui.Runtime.Window.Activate(); return Task.CompletedTask; }
        if (!Ui.Identity.CanUseWorkspace) return Task.CompletedTask;
        switch (command.Action)
        {
            case MediaAction.Play:
                return Ui.PlaybackState.CurrentTrack == null || !Ui.PlaybackState.AudioReady && !Ui.PlaybackState.AudioPreparing || Ui.PlaybackState.Paused ? ToggleAsync() : Task.CompletedTask;
            case MediaAction.Pause:
                VideoMusicGeneration = null; VideoMusicPaused = false;
                return Ui.PlaybackState.CurrentTrack != null && !Ui.PlaybackState.Paused && (Ui.PlaybackState.AudioReady || Ui.PlaybackState.AudioPreparing) ? ToggleAsync() : Task.CompletedTask;
            case MediaAction.Toggle: return ToggleAsync();
            case MediaAction.Next: return Ui.Queue.State.Snapshot.CanNext ? Ui.Queue.SkipAsync(1) : Task.CompletedTask;
            case MediaAction.Previous: return Ui.Queue.State.Snapshot.CanPrevious ? Ui.Queue.SkipAsync(-1) : Task.CompletedTask;
            case MediaAction.Stop:
                if (Ui.Queue.State.Current is { } entry) Ui.Queue.State.SetPreparation(entry.EntryId, PlaybackPreparation.Stopped);
                Ui.PlayerControls.Timeline.Buffer.Reset();
                Ui.PlayerControls.Expanded.Buffer.Reset();
                Ui.PlaybackState.Controller.Stop(); CancelSeek(); Ui.Canvas.StopCanvas(); if (Ui.PlaybackState.AudioPlayer != null) Ui.Runtime.Run(Ui.PlaybackState.AudioPlayer.StopAsync);
                Ui.PlaybackState.IsPlaying.Value = Ui.PlaybackState.Loading.Value = false;
                Ui.PlaybackState.Presence?.Clear(); Ui.RefreshLikedPlayback(); UpdateSystemMedia();
                break;
            case MediaAction.Seek:
            case MediaAction.SeekRelative:
                if (!Ui.PlaybackState.AudioReady || Ui.PlaybackState.AudioPreparing || Ui.PlaybackState.CurrentTrack == null || !double.IsFinite(command.Value) ||
                    command.TrackId != null && command.TrackId != Ui.PlaybackState.CurrentTrack.Id.ToString(CultureInfo.InvariantCulture)) break;
                QueueSeek(command.Action == MediaAction.SeekRelative ? Ui.PlayerControls.Progress.Value + command.Value : command.Value);
                if (!SeekDragging) FlushSeek();
                break;
            case MediaAction.Volume:
                if (double.IsFinite(command.Value)) Ui.PlayerControls.Volume.Value = Math.Clamp(command.Value * 100, 0, Ui.Options.Preferences.MaximumVolume);
                UpdateSystemMedia();
                break;
            case MediaAction.Shuffle: Ui.Queue.Shuffle.Value = command.Value != 0; UpdateSystemMedia(); break;
        }
        return Task.CompletedTask;
    }

    internal void DisposeSystemMedia()
    {
        ++systemMediaGeneration;
        var session = SystemMedia;
        SystemMedia = null;
        try { session?.Dispose(); }
        catch (Exception error)
        { AppLog.Failure("Pookie.Media", "Не удалось закрыть системную медиасессию", error, LogEventLevel.Warning); }
    }
}
