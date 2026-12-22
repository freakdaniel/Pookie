using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Messages;

namespace Pookie.App;

internal sealed record ChatVoiceBindings(Func<long> Account, Func<bool> Ready, string Root,
    Func<IReadOnlyList<ChatMessage>> Messages, Func<bool> Sending,
    Func<long, bool> Pending, Func<Task> SendAsync, Func<ChatComposerLayout> Composer, Action RefreshComposer,
    Func<ChatWorkspaceState> Workspace, Action<long, ChatVoiceDraft?> StoreDraft, Action SaveWorkspace,
    Action SaveDraft, Action UpdateAttachments, Action ClearAttachments, Func<Task> CloseViewerAsync);

/// <summary>Owns microphone capture, draft recovery and voice playback for the active thread.</summary>
internal sealed class ChatVoiceController(ChatPlaybackContext media, ChatAttachmentDraft attachmentDraft,
    ChatVoiceBindings ui) : IDisposable
{
    private readonly VoiceDraftFiles recordings = new(ui.Root);

    internal Func<float[]?, IChatVoiceRecorder> Factory = seed => new ChatVoiceRecorder(seed);
    internal IChatVoiceRecorder? Recorder;
    internal ChatVoiceDraft? Draft { get; private set; }
    internal ChatVideoSession? Player;
    internal bool AudioActive;
    internal bool Busy { get; private set; }
    internal string? PlayingId;
    private double? SeekRequest;
    internal long Generation { get; private set; }
    private long PlaybackGeneration;
    private TaskCompletionSource? Idle;
    internal FrameworkElement Bar = null!;
    internal TextBlock Time = null!;
    internal ChatVoiceWave Wave = null!;
    private Border chatRecordingDot = null!;
    private Button Pause = null!, Preview = null!, Continue = null!;
    private FrameworkElement DraftPlay = null!, DraftPause = null!;
    internal DispatcherTimer Timer = null!;

    internal FrameworkElement CreateView()
    {
        Time = new TextBlock().FontSize(12).Foreground(TrackButtons.OnSurface).CenterVertical().MinWidth(50);
        Wave = new ChatVoiceWave { Seek = fraction => media.Session.Run(async () =>
        {
            if (Draft == null) return;
            if (Player == null) await PlayChatVoiceDraftAsync();
            if (Player != null) SeekRequest = fraction;
        }) };
        chatRecordingDot = new Border().Width(8).Height(8).CornerRadius(4).Background(Color.FromRgb(245,91,105)).Center();
        chatRecordingDot.Transitions = [Transition.Create(UIElement.OpacityProperty,200)];
        Pause = TrackButtons.Icon(Icons.View("pause", 20), () => media.Session.Run(StopAsync), TrackButtons.Text, 36).Hint(UiText.Get("chats.voice.pause"));
        DraftPlay = Icons.PlaybackDisc(false,28,14,TrackButtons.OnSurface).Center();
        DraftPause = Icons.PlaybackDisc(true,28,14,TrackButtons.OnSurface).Center().IsVisible(false);
        Preview = TrackButtons.Icon(new Grid().Columns("*").Rows("*").Children(DraftPlay,DraftPause), () => media.Session.Run(PlayChatVoiceDraftAsync), TrackButtons.Text, 28).Hint(UiText.Get("chats.voice.playPause"));
        ((MaterialTrackButton)Preview).SuppressStateLayer();
        Continue = TrackButtons.Icon(Icons.View("microphone",20), () => media.Session.Run(ContinueAsync), TrackButtons.Text,36).Hint(UiText.Get("chats.voice.resume"));
        var lead = new Grid().Columns("*").Rows("*").Children(chatRecordingDot,Preview.Center());
        var pill = new Border().CornerRadius(20).Background(Color.FromRgb(39,57,73)).Padding(8,0,12,0).Height(36).Child(
            new Grid().Columns("28,*,Auto").Rows("*").Spacing(8).Children(lead.Column(0),Wave.Column(1).CenterVertical(),Time.Column(2)));
        Bar = new Grid().Columns("36,*,36").Rows("40").Spacing(4).Children(
            TrackButtons.Icon(Icons.View("trash",20), () => media.Session.Run(DeleteAsync),TrackButtons.Text,36).Hint(UiText.Get("chats.voice.delete")).Column(0).CenterVertical(),
            pill.Column(1).CenterVertical(),new Grid().Columns("*").Rows("*").Children(Pause.Center(),Continue.Center()).Column(2));
        Bar.IsVisible = false;
        Timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33));
        Timer.Tick += Tick;
        return Bar;
    }

    private void Tick()
    {
        Refresh();
        if (Recorder is { Recording: true, Duration: >= 300 } && !Busy) media.Session.Run(StopAsync);
        if (Player is not { } player) return;
        var state = player.Snapshot();
        if (SeekRequest is { } seek && state.Length > 0) { SeekRequest = null; player.Seek(seek); }
        if (PlayingId == null && state.Length > 0)
        {
            Wave.Progress = state.Time / (double)state.Length;
            DraftPlay.IsVisible = !state.Playing;
            DraftPause.IsVisible = state.Playing;
        }
        UpdateCards(PlayingId, state.Time / 1000d, state.Playing);
        if (state.Ended || state.Failed) media.Session.Run(StopPlaybackAsync);
    }

    private void UpdateCards(string? key, double seconds, bool playing)
    {
        foreach (var row in media.Rows().Where(r => r.Bound))
            VisualTree.Visit(row.Attachments, child =>
            {
                if (child is ChatVoiceCard card)
                    card.Update(card.Key == key ? seconds : 0, card.Key == key && playing);
            });
    }

    internal bool Recording => Recorder is { Recording: true };

    internal void SetAvailable(bool available)
    {
        if (Bar != null) Bar.IsEnabled = available && !Busy;
    }

    internal async Task ActivateSendAsync()
    {
        if (Busy) return;
        if (Recorder is { Recording: true }) { await StopAsync(); return; }
        if (media.Input().Text.Trim().Length == 0 && attachmentDraft.Files.Length == 0 && attachmentDraft.Gif == null && Draft == null) { await ContinueAsync(); return; }
        await ui.SendAsync();
    }

    private bool IsCurrent(long generation, long account, long peer) => !media.Session.Disposed() && generation == Generation && account == ui.Account() && media.Session.Peer() == peer;

    internal async Task ContinueAsync()
    {
        if (media.Session.Disposed() || media.Closing() || ui.Sending() || Busy || media.Session.Peer() is not { } peer || ui.Pending(peer)) return;
        Busy = true;
        var idle = Idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = media.Resources.Track(idle.Task);
        var generation = ++Generation; var account = ui.Account();
        var token = media.Session.AccountToken();
        try
        {
            await StopPlaybackAsync();
            if (!IsCurrent(generation, account, peer)) return;
            await ui.CloseViewerAsync();
            if (!IsCurrent(generation, account, peer)) return;
            AudioActive = true; await media.SuspendMusic();
            if (!IsCurrent(generation, account, peer)) return;
            if (Recorder == null)
            {
                float[]? seed = null;
                try
                {
                    if (Draft is { } draft)
                    {
                        var bytes = await File.ReadAllBytesAsync(draft.Path, token);
                        try { seed = await Task.Run(() => ChatVoicePcm.Decode(bytes), token); }
                        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
                    }
                    if (!IsCurrent(generation, account, peer)) return;
                    Recorder = Factory(seed);
                }
                finally { if (seed != null) Array.Clear(seed); }
            }
            var recorder = Recorder;
            await recorder.ResumeAsync(token);
            if (!IsCurrent(generation, account, peer)) { await recorder.CancelAsync(); return; }
            Timer.Start(); Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (IsCurrent(generation, account, peer))
            { media.Status.Value = UiText.Get("chats.voice.microphonePermission"); AudioActive = false; media.RestoreMusic(); }
        }
        finally
        {
            if (Idle == idle) Busy = false;
            if (IsCurrent(generation, account, peer)) ui.RefreshComposer();
            idle.TrySetResult();
        }
    }

    internal async Task StopAsync()
    {
        if (Recorder is not { Recording: true } recorder || Busy || media.Session.Peer() is not { } peer) return;
        Busy = true;
        var idle = Idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = media.Resources.Track(idle.Task);
        var account = ui.Account(); var generation = Generation;
        var token = media.Session.AccountToken();
        try
        {
            var result = await recorder.FinishAsync(token);
            try
            {
                if (!IsCurrent(generation, account, peer)) return;
                var path = await recordings.WriteAsync(account, result, token);
                if (!IsCurrent(generation, account, peer)) { recordings.Delete(account, path); return; }
                if (Draft is { } old && old.Path != path) recordings.Delete(account, old.Path);
                Draft = new(path, result.Metadata);
                ui.StoreDraft(peer, Draft);
                attachmentDraft.Files = [path]; ui.UpdateAttachments();
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(result.Data); }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (IsCurrent(generation, account, peer)) media.Status.Value = UiText.Get("chats.voice.saveFailed"); }
        finally
        {
            if (Idle == idle) Busy = false;
            if (IsCurrent(generation, account, peer)) { AudioActive = false; media.RestoreMusic(); Refresh(); ui.RefreshComposer(); }
            idle.TrySetResult();
        }
    }

    internal void Refresh()
    {
        if (Bar == null) return;
        var active = Recorder is { Recording: true };
        var finishing = Busy && Recorder is { Recording: false };
        var duration = active || finishing ? Recorder!.Duration : Draft?.Metadata.Duration ?? 0;
        ui.Composer().SetVoiceMode(active || finishing || Draft != null);
        Time.Text = $"{(int)duration / 60}:{(int)duration % 60:00}" + (active ? $",{(int)(duration * 10) % 10}" : "");
        chatRecordingDot.IsVisible = active || finishing; chatRecordingDot.Opacity = active && DateTimeOffset.UtcNow.Millisecond < 500 ? 1 : .35;
        if (active || finishing) Wave.UpdateLive(Recorder!.Meter);
        else Wave.Peaks = Draft?.Metadata.Peaks ?? [];
        Pause.IsVisible = active || finishing; Preview.IsVisible = !active && !finishing && Draft != null;
        Continue.IsVisible = !active && !finishing && Draft is { Metadata.Duration: < 300 };
        if (!active && Player == null) Timer.Stop();
    }

    private async Task PlayChatVoiceDraftAsync()
    {
        if (Player != null) { await Player.ToggleAsync(); return; }
        if (Draft == null || media.Session.Peer() is not { } peer) return;
        var generation = Generation; var playback = PlaybackGeneration; var account = ui.Account();
        var bytes = await File.ReadAllBytesAsync(Draft.Path);
        if (!IsCurrent(generation,account,peer) || playback != PlaybackGeneration) { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); return; }
        await PlayBytesAsync(bytes);
    }

    internal Task PlayBytesAsync(byte[] bytes, string? messageKey = null) =>
        media.Resources.Track(PlayChatVoiceBytesCoreAsync(bytes, messageKey));

    private async Task PlayChatVoiceBytesCoreAsync(byte[] bytes, string? messageKey)
    {
        var request = ++PlaybackGeneration;
        var generation = Generation;
        try
        {
            if (media.Session.Disposed() || media.Closing()) return;
            await StopPlaybackAsync(invalidate: false);
            if (media.Session.Disposed() || request != PlaybackGeneration || generation != Generation) return;
            await ui.CloseViewerAsync();
            if (media.Session.Disposed() || request != PlaybackGeneration || generation != Generation) return;
            AudioActive = true;
            await media.SuspendMusic();
            if (media.Session.Disposed() || request != PlaybackGeneration || generation != Generation) return;
            using var startup = media.Resources.Start(bytes);
            await startup.Ready;
            if (media.Session.Disposed() || media.Closing() || request != PlaybackGeneration || generation != Generation || !startup.TryTake(out var player)) return;
            Player = player; PlayingId = messageKey; Timer.Start();
        }
        catch { if (request == PlaybackGeneration) { AudioActive = false; media.RestoreMusic(); media.Status.Value = UiText.Get("chats.voice.playbackFailed"); } }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    internal Task StopPlaybackAsync() => StopPlaybackAsync(invalidate: true);
    private async Task StopPlaybackAsync(bool invalidate)
    {
        if (invalidate) ++PlaybackGeneration;
        var request = PlaybackGeneration;
        var player = Player;
        Player = null; PlayingId = null; SeekRequest = null;
        DraftPlay.IsVisible = true; DraftPause.IsVisible = false; Wave.Progress = 0;
        UpdateCards(null, 0, false);
        if (player != null) await media.Resources.ReleaseAsync(player);
        if (request == PlaybackGeneration) { AudioActive = false; media.RestoreMusic(); }
    }

    internal FrameworkElement CreateCard(string messageId, int index, ChatVoiceMetadata metadata)
    {
        var key = messageId + ":" + index;
        return new ChatVoiceCard(key, metadata, () => media.Session.Run(() => ActivateMessageAsync(messageId, index)), fraction => media.Session.Run(async () =>
        { if (PlayingId != key) await ActivateMessageAsync(messageId, index); if (PlayingId == key) SeekRequest = fraction; }));
    }

    internal async Task ActivateMessageAsync(string messageId, int index)
    {
        var key = messageId + ":" + index;
        if (PlayingId == key && Player != null) { await Player.ToggleAsync(); return; }
        var message = ui.Messages().FirstOrDefault(m => m.Id == messageId); var peer = media.Session.Peer();
        if (message == null || peer == null) return;
        if (media.Attachments.Cache.Find(message) == null && !await media.Attachments.EnsureAsync(message, peer.Value)) return;
        if (media.Session.Peer() != peer || media.Attachments.Cache.Find(message)?.Attachments.ElementAtOrDefault(index) is not { Voice: not null } file) return;
        if (Recorder is { Recording: true, Paused: false }) Recorder.Pause();
        await PlayBytesAsync(file.Data.ToArray(), key);
    }

    internal async Task DeleteAsync()
    {
        ++Generation; await StopPlaybackAsync(); await RetireRecorderAsync();
        if (Draft is { } draft) recordings.Delete(ui.Account(), draft.Path);
        Draft = null;
        Wave.ResetLive();
        AudioActive = false;
        media.RestoreMusic();
        ui.ClearAttachments();
        if (media.Session.Peer() is { } peer) ui.StoreDraft(peer, null);
        else ui.SaveWorkspace();
        Refresh(); ui.RefreshComposer();
    }

    internal async Task FinishBeforeCloseAsync()
    {
        if (Busy && Idle is { } idle) await idle.Task;
        if (media.Session.Settings().ChatSaveDrafts) await StopAsync();
        else if (Recorder != null) await Recorder.CancelAsync();
        ui.SaveDraft();
    }

    internal void CleanupFiles()
    {
        // Closing during async restore must not treat an unread draft index as
        // an empty one and delete its durable recordings.
        var account = ui.Account();
        if (account <= 0 || !ui.Ready()) return;
        var keep = media.Session.Settings().ChatSaveDrafts
            ? ui.Workspace().Drafts?.Values.Select(d => d.Voice?.Path).OfType<string>().ToHashSet(StringComparer.Ordinal) ?? []
            : [];
        var cutoff = DateTime.UtcNow.AddDays(-1);
        media.Session.Run(() => Task.Run(() => recordings.Cleanup(account, keep, cutoff)));
    }

    internal async Task ClearDraftsAsync()
    {
        var drafts = ui.Workspace().Drafts?.Values.Select(d => d.Voice).OfType<ChatVoiceDraft>().ToArray() ?? [];
        await DeleteAsync();
        foreach (var draft in drafts) recordings.Delete(ui.Account(), draft.Path);
    }

    internal void Reset()
    {
        ++Generation; ++PlaybackGeneration; var recorder = Recorder; var player = Player;
        Recorder = null; Player = null; Draft = null; AudioActive = false; Busy = false;
        Idle = null; Timer?.Stop(); Wave?.ResetLive(); ui.Composer()?.SetVoiceMode(false,snap:true);
        if (recorder != null) _ = media.Resources.ReleaseAsync(recorder);
        if (player != null) _ = media.Resources.ReleaseAsync(player);
        media.RestoreMusic();
    }

    internal void RestoreDraft(long peer)
    {
        Draft = null;
        if (ui.Workspace().Drafts?.GetValueOrDefault(peer)?.Voice is { } draft &&
            recordings.CanRestore(ui.Account(), draft.Path))
        {
            Draft = draft;
            attachmentDraft.Files = [draft.Path];
            ui.UpdateAttachments();
        }
        Refresh();
    }

    internal Task RetireRecorderAsync()
    {
        var recorder = Recorder; Recorder = null;
        return recorder == null ? Task.CompletedTask : media.Resources.ReleaseAsync(recorder);
    }


    internal void OnSent(IEnumerable<string> files)
    {
        if (Draft is not { } sent || !files.Contains(sent.Path)) return;
        recordings.Delete(ui.Account(), sent.Path);
        Draft = null;
        Refresh();
    }

    internal void InvalidatePlayback() => ++PlaybackGeneration;

    internal async Task LeaveThreadAsync()
    {
        if (Busy && Idle is { } idle) await idle.Task;
        ++Generation;
        await StopAsync();
        await StopPlaybackAsync();
        await RetireRecorderAsync();
    }

    internal async Task PauseForVideoAsync()
    {
        await StopPlaybackAsync();
        if (Recorder is { Recording: true, Paused: false }) Recorder.Pause();
    }

    /// <summary>Stops recording and playback and releases the UI timer.</summary>
    public void Dispose()
    {
        Reset();
        Timer.Dispose();
    }
}
