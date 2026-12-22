using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyShareMessageSendingAsync(SoundCloudTrack track)
    {
        var transport = api.BrowserTransport!;
        var fixture = new ShareMessageFixture(transport);
        api.BrowserTransport = fixture;
        await chats.Data.EnsureAccountAsync();
        var conversations = chats.Data.Conversations.ToArray();
        var selected = chats.Data.Recipient; var input = chats.Composer.Input.Text;
        var drafts = chats.Data.Drafts.ToDictionary();
        var initialPage = page.Value;
        var peer = new SoundCloudUser { Id = 77, Username = "Получатель", FullName = "Александр Соколов" };
        try
        {
            chats.PollTimer.Stop();
            chats.Data.Inbox.ReplaceDialogs([]);
            foreach (var index in Enumerable.Range(0, 12))
                chats.Data.Inbox.AddMissing(new("share-message-" + index, peer with { Id = 77 + index, Username = "Получатель " + index }, null, true));
            sharing.OpenTrack(track); sharing.SelectTab(1);
            await sharing.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Resizing && sharing.RecipientChoices.Children.Count == 12);
            sharing.RecipientResults.AutoHideScrollBars = false;
            var bar = (ScrollBar)VisualTree.Find(sharing.RecipientResults, element => element is ScrollBar { Orientation: Orientation.Vertical, IsVisible: true })!;
            if (bar == null || Math.Abs(bar.Bounds.Right - sharing.Content.BodyBounds.Right + 6) > 1 || bar.Bounds.X <= sharing.SearchGlass.Bounds.Right)
                throw new InvalidOperationException("Recipient scrollbar did not move into the card's outer gutter.");
            if (Window.HitTest(bar.Bounds.Center) is not { } hit || hit != bar && !bar.IsAncestorOf(hit))
                throw new InvalidOperationException("Recipient scrollbar is outside its parents' hit-test bounds.");
            if (sharing.SearchGlass.Background.A == 255 || sharing.SearchGlass.Glyph.Ink != MutedIcon)
                throw new InvalidOperationException("Recipient search lost glass or its resting icon color.");
            CaptureUiPreview("share-recipients-scroll");
            fixture.SearchHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sharing.RecipientSearch.Text = "али";
            var searching = sharing.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => sharing.SearchGlass.Glyph.Progress is > 0 and < 1);
            CaptureUiPreview("share-search-to-spinner");
            await WaitForLikedLayoutAsync(() => sharing.SearchGlass.Glyph.Progress == 1 && sharing.SearchGlass.Glyph.SpinnerRunning);
            if (sharing.SearchGlass.Glyph.Ink != Color.White) throw new InvalidOperationException("Typing did not turn the magnifier white.");
            sharing.RecipientSearch.Text = "";
            await WaitForLikedLayoutAsync(() => sharing.SearchGlass.Glyph.Progress is > 0 and < 1);
            CaptureUiPreview("share-search-from-spinner");
            await searching;
            fixture.SearchHold.SetResult(); fixture.SearchHold = null;
            await sharing.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => !sharing.SearchGlass.Glyph.Animating && !sharing.SearchGlass.Glyph.SpinnerRunning);
            if (sharing.SearchGlass.Glyph.Ink != MutedIcon || sharing.RecipientChoices.Children.Count != 12)
                throw new InvalidOperationException("Clearing a pending search retained old results or a loading icon.");
            sharing.SetRecipient(peer);
            sharing.ComposeText.Text = string.Join("\n", Enumerable.Repeat("Длинный комментарий к треку", 20));
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.ComposeText.ActualHeight > 0);
            bar = (ScrollBar)VisualTree.Find(sharing.ComposeText, element => element is ScrollBar { Orientation: Orientation.Vertical, IsVisible: true })!;
            if (bar == null || Math.Abs(bar.Bounds.Right - sharing.Content.BodyBounds.Right + 6) > 1 || bar.Bounds.X <= sharing.MessageField.Surface.Bounds.Right)
                throw new InvalidOperationException("Message scrollbar did not move outside the glass field.");
            if (Window.HitTest(bar.Bounds.Center) is not { } editorHit || editorHit != bar && !bar.IsAncestorOf(editorHit))
                throw new InvalidOperationException("The message scrollbar is not clickable in the gutter.");
            if (sharing.MessageField.Surface.Background.A == 255 || sharing.ComposeText.Background.A != 0 ||
                sharing.RecipientEdit.Content is not Image || sharing.RecipientEdit.StyleName != TrackButtons.Glass ||
                ((MaterialTrackButton)sharing.Send).GlassAccentSurface != TrackButtons.BlueGlassAccent || sharing.SendLabel.Text != "Отправить")
                throw new InvalidOperationException("Message fields lost glass, pencil editing or the blue send button.");
            CaptureUiPreview("share-message-scroll");
            RouteWaveformClick(SettingsCenter(sharing.RecipientEdit));
            await WaitForLikedLayoutAsync(() => sharing.Recipient == null && !sharing.RecipientSearch.IsFocused);
            sharing.SetRecipient(peer); sharing.ComposeText.Text = "Послушай";
            sharing.ApplyTime(83);
            var body = "Послушай\n" + sharing.Link.Text;
            chats.Data.Recipient = new() { Id = 91, Username = "Другой чат" };
            chats.Composer.Input.Text = "Старый черновик";
            chats.Data.Inbox.SetDraft(91, chats.Composer.Input.Text); chats.Data.Inbox.SetDraft(77, "Отдельный черновик получателю");
            fixture.SendHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RouteWaveformClick(SettingsCenter(sharing.Send));
            await WaitForLikedLayoutAsync(() => fixture.Sends == 1 && sharing.Sending);
            await WaitForLikedLayoutAsync(() => sharing.SendBusy.Progress == 1 && sharing.SendBusy.SpinnerRunning);
            if (sharing.Send.IsEnabled || sharing.SendLabel.Text != "Отправить" || fixture.Last?.Body != body ||
                chats.Data.LocalStore!.Load().Pending.All(pending => pending.RecipientId != 77 || pending.Body != body))
                throw new InvalidOperationException("Share did not persist a single background send before POST.");
            await sharing.SendMessageAsync();
            sharing.Close(true);
            sharing.OpenTrack(track with { Title = "Другой трек" }); sharing.SelectTab(1); sharing.SetRecipient(peer with { Id = 78 });
            sharing.ComposeText.Text = "Новый текст";
            fixture.SendHold.SetResult();
            await WaitForLikedLayoutAsync(() => !sharing.Sending);
            if (fixture.Sends != 1 || page.Value != initialPage || chats.Data.Recipient?.Id != 91 || chats.Composer.Input.Text != "Старый черновик" ||
                chats.Data.Drafts.GetValueOrDefault(77) != "Отдельный черновик получателю" || !sharing.Dialog.IsOpen ||
                sharing.Target?.Title != "Другой трек" || sharing.ComposeText.Text != "Новый текст" || chats.Data.Pending.ContainsKey(77) ||
                chats.Data.Conversations.FirstOrDefault(row => row.Recipient.Id == 77)?.LastMessage?.Body != body)
                throw new InvalidOperationException("Background send changed navigation/drafts, duplicated POST or closed a newer Share dialog.");
            sharing.SetRecipient(peer with { Id = 79 });
            fixture.SendHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var closingSend = sharing.SendMessageAsync();
            await WaitForLikedLayoutAsync(() => fixture.Sends == 2 && sharing.SendBusy.Progress == 1 && sharing.SendBusy.SpinnerRunning);
            CaptureUiPreview("share-send-busy");
            fixture.SendHold.SetResult(); await closingSend;
            if (!sharing.Dialog.IsVisible || !sharing.SendBusy.Busy || sharing.SendBusy.Progress != 1 || sharing.SendLabel.Text != "Отправить")
                throw new InvalidOperationException("Confirmed sending reset the button before the modal finished closing.");
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
            if (sharing.SendBusy.Busy || sharing.SendBusy.Progress != 0 || sharing.SendBusy.SpinnerRunning)
                throw new InvalidOperationException("Busy send state did not reset after modal closing.");
            sharing.OpenTrack(track with { Title = "Другой трек" }); sharing.SelectTab(1); sharing.SetRecipient(peer with { Id = 78 });
            sharing.ComposeText.Text = "Новый текст";
            fixture.SendHold = null; fixture.Reject = true;
            await sharing.SendMessageAsync();
            if (!sharing.Dialog.IsOpen || sharing.ComposeText.Text != "Новый текст" || !sharing.Send.IsEnabled || chats.Data.Pending.ContainsKey(78))
                throw new InvalidOperationException("Rejected sending lost text or prevented an explicit retry.");
            fixture.Reject = false; fixture.LoseAcknowledgement = true;
            await sharing.SendMessageAsync();
            var sends = fixture.Sends;
            await sharing.SendMessageAsync();
            if (sharing.Send.IsEnabled || !chats.Data.Pending.ContainsKey(78) || fixture.Sends != sends ||
                !sharing.Message.Text.Contains("не подтверждена") || sharing.ComposeText.Text != "Новый текст")
                throw new InvalidOperationException("Uncertain sending was replayed or presented as confirmed delivery.");
            Console.WriteLine("SHARE_MESSAGE_OK: glass search/editor, white input glyph, reversible spinner, clickable outer scrollbars, pencil editing, blue direct sending, durable single POST, unchanged navigation/drafts, stale dialog isolation and lost-ack protection");
        }
        finally
        {
            fixture.SearchHold?.TrySetResult(); fixture.SendHold?.TrySetResult();
            sharing.Close(true); api.BrowserTransport = transport;
            sharing.RecipientResults.AutoHideScrollBars = true;
            chats.Data.Inbox.RemovePending(77); chats.Data.Inbox.RemovePending(78);
            chats.Data.Recipient = selected; chats.Composer.Input.Text = input;
            chats.Data.Inbox.ClearDrafts(); foreach (var pair in drafts) chats.Data.Inbox.SetDraft(pair.Key, pair.Value);
            chats.Data.Inbox.ReplaceDialogs(conversations);
            chats.Data.SaveState(); chats.Composer.Refresh();
        }
    }

    private sealed class ShareMessageFixture(ISoundCloudTransport inner) : ISoundCloudBrowserTransport
    {
        internal TaskCompletionSource? SearchHold, SendHold;
        internal int Sends;
        internal bool Reject, LoseAcknowledgement;
        internal ChatRequest? Last;
        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath == "/search/users" && SearchHold != null)
                await SearchHold.Task.WaitAsync(cancellationToken);
            return await inner.GetJsonAsync(uri, cancellationToken);
        }
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default) =>
            inner.SetLikedAsync(userId, trackId, liked, cancellationToken);
        public async Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Kind != "send" || request.UserId != 42) throw new InvalidOperationException("Share opened or read an unrelated chat.");
            Last = request; Sends++;
            if (SendHold != null) await SendHold.Task.WaitAsync(cancellationToken);
            if (Reject) throw new SoundCloudException("Тестовый отказ отправки.", 403);
            if (LoseAcknowledgement) throw new HttpRequestException("Fixture lost acknowledgement after accepting send.");
            return JsonSerializer.SerializeToDocument(new
            {
                id = "42:" + request.RecipientId,
                users = new[] { new { id = 42L, username = "Ты" }, new { id = request.RecipientId, username = "Получатель" } }, read = true,
                last_message = new { id = "share-sent-" + Sends, sender_urn = "soundcloud:users:42", content = request.Body, sent_at = DateTimeOffset.UtcNow.ToString("O") }
            });
        }
    }
}
