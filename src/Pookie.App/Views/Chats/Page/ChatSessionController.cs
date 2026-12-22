using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Coordinates transitions between conversations, account resets and shutdown of chat activity.</summary>
internal sealed class ChatSessionController(ChatPageContext app, ChatPageShell shell, ChatDataController Data,
    ChatMessageList Messages, ChatInboxController Inbox, ChatThreadController Thread, ChatScrollCoordinator Scroll,
    ChatIdentityController Identity, ChatQuoteController Quotes, ChatComposerController Composer,
    ChatOverlayController Overlays, ChatEmojiController Emoji, ChatPreferencesController Preferences,
    ChatMediaLifetime Resources, ChatMediaController Attachments, ChatMediaPresenter MediaView,
    ChatVoiceController Voice, Func<ChatColumns> columns,
    ObservableValue<string> InboxStatus, ObservableValue<string> ThreadStatus)
{
    internal DispatcherTimer PollTimer { get; private set; } = null!;

    internal void Attach()
    {
        PollTimer = new(TimeSpan.FromSeconds(1));
        PollTimer.Tick += Data.PollIfDue;
        app.Page.Changed += PageChanged;
    }

    internal void Detach()
    {
        Closing = true;
        app.Page.Changed -= PageChanged;
        PollTimer.Tick -= Data.PollIfDue;
        PollTimer.Dispose();
    }

    internal bool Closing;

    internal async Task BeforeCloseAsync()
    {
        Closing = true;
        shell.Workspace().IsEnabled = shell.Workspace().IsHitTestVisible = false;
        Voice.InvalidatePlayback();
        Resources.CancelStarts(renew: false);
        Data.Polling.Cancel();
        try { await Voice.FinishBeforeCloseAsync(); Scroll.Remember(); }
        finally
        {
            CancelReads();
            foreach (var row in Messages.Rows) MediaView.StopAnimations(row.Attachments);
            await Voice.StopPlaybackAsync();
            await Voice.RetireRecorderAsync();
            Data.RetireHistory();
            await Data.FlushAsync();
        }
    }

    internal Task OpenAsync() => app.Pages.LoadAsync(new(Page.Chats), async _ =>
    {
        await Data.EnsureAccountAsync();
        await Data.RestoreHistoryAsync();
        columns().Selected = Data.Recipient != null;
        Thread.Refresh();
        await Data.RefreshAsync();
    });

    internal void Reset()
    {
        Resources.CancelStarts(renew: true);
        Data.ResetEnvelopes();
        Quotes.Clear();
        Composer.PrepareReset();
        Voice.Reset();
        Overlays.CloseDetails();
        Scroll.State.StopFollowing();
        Overlays.ResetDetails();
        CancelReads();
        Emoji.Reset();
        Overlays.Menu.Close(true);
        Data.StopAccount();
        Composer.ResetDelivery();
        Identity.ResetAvatar();
        var persistenceClosing = Data.ClearAccount();
        Preferences.ClearVisualCache();
        Messages.Items.Clear();
        Inbox.Items.Clear();
        Inbox.RefreshBadge();
        Attachments.Clear(clearSummaries: true);
        Composer.ClearAttachments();
        Data.AwaitRetirement(persistenceClosing);
        Scroll.State.Reset();
        if (Identity.Name != null)
        {
            Identity.Name.Text = UiText.Get("chats.messages.heading");
            Messages.FloatingDate.IsVisible = false;
            Identity.Name.InvalidateMeasure();
            columns().Selected = false;
            Composer.SetText("");
            InboxStatus.Value = ThreadStatus.Value = "";
            Inbox.HidePagination();
            Thread.RefreshLoading();
            Composer.Refresh();
        }
    }

    internal void CancelReads()
    {
        Scroll.Stop();
        Overlays.CloseMedia();
        Attachments.CancelAutomatic();
        Attachments.CancelKlipy();
        Data.CancelReads();
        if (Composer.Surface != null) Composer.SetDragging(false);
        Messages.DateLayer?.ResetOverlay();
        foreach (var row in Messages.Rows) VisualTree.Visit(row.Attachments, child => { if (child is ChatPhotoFrame frame) frame.Stop(); });
    }

    internal void LeaveThread()
    {
        Composer.SaveDraft();
        Overlays.LeaveThread();
        Data.Workspace = Data.Workspace with { SavedOpen = false };
        app.Window().PerformLayout();
        Scroll.Remember();
        Composer.ClearAttachments();
        CancelReads();
        Composer.Surface.SnapNextLayout();
        foreach (var row in Messages.Rows) row.Clear();
    }

    private void PageChanged()
    {
        if (app.Page.Value == Page.Chats)
        {
            PollTimer.Start();
            return;
        }

        app.Run(Voice.StopAsync);
        app.Run(Voice.StopPlaybackAsync);
        if (!app.Settings().ChatBackgroundRefresh) Data.Polling.Cancel();
        Inbox.Pause();
        Messages.Loading.Pause();
        Emoji.Close();
        CancelReads();
        Composer.SaveDraft();
        Composer.SetDragging(false);
        foreach (var row in Messages.Rows) row.Spinner.IsActive = false;
    }
}
