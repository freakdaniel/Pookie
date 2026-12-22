using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyShareMessageSendingAsync(SoundCloudTrack track)
    {
        var transport = _runtime.Api.BrowserTransport!;
        var fixture = new ShareMessageFixture(transport);
        _runtime.Api.BrowserTransport = fixture;
        await _chat.Page.Data.EnsureAccountAsync();
        var conversations = _chat.Page.Data.Conversations.ToArray();
        var selected = _chat.Page.Data.Recipient; var input = _chat.Page.Composer.Input.Text;
        var drafts = _chat.Page.Data.Drafts.ToDictionary();
        var initialPage = _navigation.CurrentPage.Value;
        var peer = new SoundCloudUser { Id = 77, Username = "Получатель", FullName = "Александр Соколов" };
        try
        {
            _chat.Page.Session.PollTimer.Stop();
            _chat.Page.Data.Inbox.ReplaceDialogs([]);
            foreach (var index in Enumerable.Range(0, 12))
                _chat.Page.Data.Inbox.AddMissing(new("share-message-" + index, peer with { Id = 77 + index, Username = "Получатель " + index }, null, true));
            _dialogsView.ShareDialog.OpenTrack(track); _dialogsView.ShareDialog.SelectTab(1);
            await _dialogsView.ShareDialog.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.RecipientChoices.Children.Count == 12);
            _dialogsView.ShareDialog.RecipientResults.AutoHideScrollBars = false;
            var bar = (ScrollBar)VisualTree.Find(_dialogsView.ShareDialog.RecipientResults, element => element is ScrollBar { Orientation: Orientation.Vertical, IsVisible: true })!;
            if (bar == null || Math.Abs(bar.Bounds.Right - _dialogsView.ShareDialog.Content.BodyBounds.Right + 6) > 1 || bar.Bounds.X <= _dialogsView.ShareDialog.SearchGlass.Bounds.Right)
                throw new InvalidOperationException("Recipient scrollbar did not move into the card's outer gutter.");
            if (Window.HitTest(bar.Bounds.Center) is not { } hit || hit != bar && !bar.IsAncestorOf(hit))
                throw new InvalidOperationException("Recipient scrollbar is outside its parents' hit-test bounds.");
            if (_dialogsView.ShareDialog.SearchGlass.Background.A == 255 || _dialogsView.ShareDialog.SearchGlass.Glyph.Ink != ShellAppearance.MutedIcon)
                throw new InvalidOperationException("Recipient search lost glass or its resting icon color.");
            CaptureUiPreview("share-recipients-scroll");
            fixture.SearchHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _dialogsView.ShareDialog.RecipientSearch.Text = "али";
            var searching = _dialogsView.ShareDialog.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.SearchGlass.Glyph.Progress is > 0 and < 1);
            CaptureUiPreview("share-search-to-spinner");
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.SearchGlass.Glyph.Progress == 1 && _dialogsView.ShareDialog.SearchGlass.Glyph.SpinnerRunning);
            if (_dialogsView.ShareDialog.SearchGlass.Glyph.Ink != Color.White) throw new InvalidOperationException("Typing did not turn the magnifier white.");
            _dialogsView.ShareDialog.RecipientSearch.Text = "";
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.SearchGlass.Glyph.Progress is > 0 and < 1);
            CaptureUiPreview("share-search-from-spinner");
            await searching;
            fixture.SearchHold.SetResult(); fixture.SearchHold = null;
            await _dialogsView.ShareDialog.SearchRecipientsAsync();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.SearchGlass.Glyph.Animating && !_dialogsView.ShareDialog.SearchGlass.Glyph.SpinnerRunning);
            if (_dialogsView.ShareDialog.SearchGlass.Glyph.Ink != ShellAppearance.MutedIcon || _dialogsView.ShareDialog.RecipientChoices.Children.Count != 12)
                throw new InvalidOperationException("Clearing a pending search retained old results or a loading icon.");
            _dialogsView.ShareDialog.SetRecipient(peer);
            _dialogsView.ShareDialog.ComposeText.Text = string.Join("\n", Enumerable.Repeat("Длинный комментарий к треку", 20));
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.ComposeText.ActualHeight > 0);
            bar = (ScrollBar)VisualTree.Find(_dialogsView.ShareDialog.ComposeText, element => element is ScrollBar { Orientation: Orientation.Vertical, IsVisible: true })!;
            if (bar == null || Math.Abs(bar.Bounds.Right - _dialogsView.ShareDialog.Content.BodyBounds.Right + 6) > 1 || bar.Bounds.X <= _dialogsView.ShareDialog.MessageField.Surface.Bounds.Right)
                throw new InvalidOperationException("Message scrollbar did not move outside the glass field.");
            if (Window.HitTest(bar.Bounds.Center) is not { } editorHit || editorHit != bar && !bar.IsAncestorOf(editorHit))
                throw new InvalidOperationException("The message scrollbar is not clickable in the gutter.");
            if (_dialogsView.ShareDialog.MessageField.Surface.Background.A == 255 || _dialogsView.ShareDialog.ComposeText.Background.A != 0 ||
                _dialogsView.ShareDialog.RecipientEdit.Content is not Image || _dialogsView.ShareDialog.RecipientEdit.StyleName != TrackButtons.Glass ||
                ((MaterialTrackButton)_dialogsView.ShareDialog.Send).GlassAccentSurface != TrackButtons.BlueGlassAccent || _dialogsView.ShareDialog.SendLabel.Text != "Отправить")
                throw new InvalidOperationException("Message fields lost glass, pencil editing or the blue send button.");
            CaptureUiPreview("share-message-scroll");
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.RecipientEdit));
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Recipient == null && !_dialogsView.ShareDialog.RecipientSearch.IsFocused);
            _dialogsView.ShareDialog.SetRecipient(peer); _dialogsView.ShareDialog.ComposeText.Text = "Послушай";
            _dialogsView.ShareDialog.ApplyTime(83);
            var body = "Послушай\n" + _dialogsView.ShareDialog.Link.Text;
            _chat.Page.Data.Recipient = new() { Id = 91, Username = "Другой чат" };
            _chat.Page.Composer.Input.Text = "Старый черновик";
            _chat.Page.Data.Inbox.SetDraft(91, _chat.Page.Composer.Input.Text); _chat.Page.Data.Inbox.SetDraft(77, "Отдельный черновик получателю");
            fixture.SendHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.Send));
            await WaitForLikedLayoutAsync(() => fixture.Sends == 1 && _dialogsView.ShareDialog.Sending);
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.SendBusy.Progress == 1 && _dialogsView.ShareDialog.SendBusy.SpinnerRunning);
            if (_dialogsView.ShareDialog.Send.IsEnabled || _dialogsView.ShareDialog.SendLabel.Text != "Отправить" || fixture.Last?.Body != body ||
                _chat.Page.Data.LocalStore!.Load().Pending.All(pending => pending.RecipientId != 77 || pending.Body != body))
                throw new InvalidOperationException("Share did not persist a single background send before POST.");
            await _dialogsView.ShareDialog.SendMessageAsync();
            _dialogsView.ShareDialog.Close(true);
            _dialogsView.ShareDialog.OpenTrack(track with { Title = "Другой трек" }); _dialogsView.ShareDialog.SelectTab(1); _dialogsView.ShareDialog.SetRecipient(peer with { Id = 78 });
            _dialogsView.ShareDialog.ComposeText.Text = "Новый текст";
            fixture.SendHold.SetResult();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Sending);
            if (fixture.Sends != 1 || _navigation.CurrentPage.Value != initialPage || _chat.Page.Data.Recipient?.Id != 91 || _chat.Page.Composer.Input.Text != "Старый черновик" ||
                _chat.Page.Data.Drafts.GetValueOrDefault(77) != "Отдельный черновик получателю" || !_dialogsView.ShareDialog.Dialog.IsOpen ||
                _dialogsView.ShareDialog.Target?.Title != "Другой трек" || _dialogsView.ShareDialog.ComposeText.Text != "Новый текст" || _chat.Page.Data.Pending.ContainsKey(77) ||
                _chat.Page.Data.Conversations.FirstOrDefault(row => row.Recipient.Id == 77)?.LastMessage?.Body != body)
                throw new InvalidOperationException("Background send changed navigation/drafts, duplicated POST or closed a newer Share dialog.");
            _dialogsView.ShareDialog.SetRecipient(peer with { Id = 79 });
            fixture.SendHold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var closingSend = _dialogsView.ShareDialog.SendMessageAsync();
            await WaitForLikedLayoutAsync(() => fixture.Sends == 2 && _dialogsView.ShareDialog.SendBusy.Progress == 1 && _dialogsView.ShareDialog.SendBusy.SpinnerRunning);
            CaptureUiPreview("share-send-busy");
            fixture.SendHold.SetResult(); await closingSend;
            if (!_dialogsView.ShareDialog.Dialog.IsVisible || !_dialogsView.ShareDialog.SendBusy.Busy || _dialogsView.ShareDialog.SendBusy.Progress != 1 || _dialogsView.ShareDialog.SendLabel.Text != "Отправить")
                throw new InvalidOperationException("Confirmed sending reset the button before the modal finished closing.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
            if (_dialogsView.ShareDialog.SendBusy.Busy || _dialogsView.ShareDialog.SendBusy.Progress != 0 || _dialogsView.ShareDialog.SendBusy.SpinnerRunning)
                throw new InvalidOperationException("Busy send state did not reset after modal closing.");
            _dialogsView.ShareDialog.OpenTrack(track with { Title = "Другой трек" }); _dialogsView.ShareDialog.SelectTab(1); _dialogsView.ShareDialog.SetRecipient(peer with { Id = 78 });
            _dialogsView.ShareDialog.ComposeText.Text = "Новый текст";
            fixture.SendHold = null; fixture.Reject = true;
            await _dialogsView.ShareDialog.SendMessageAsync();
            if (!_dialogsView.ShareDialog.Dialog.IsOpen || _dialogsView.ShareDialog.ComposeText.Text != "Новый текст" || !_dialogsView.ShareDialog.Send.IsEnabled || _chat.Page.Data.Pending.ContainsKey(78))
                throw new InvalidOperationException("Rejected sending lost text or prevented an explicit retry.");
            fixture.Reject = false; fixture.LoseAcknowledgement = true;
            await _dialogsView.ShareDialog.SendMessageAsync();
            var sends = fixture.Sends;
            await _dialogsView.ShareDialog.SendMessageAsync();
            if (_dialogsView.ShareDialog.Send.IsEnabled || !_chat.Page.Data.Pending.ContainsKey(78) || fixture.Sends != sends ||
                !_dialogsView.ShareDialog.Message.Text.Contains("не подтверждена") || _dialogsView.ShareDialog.ComposeText.Text != "Новый текст")
                throw new InvalidOperationException("Uncertain sending was replayed or presented as confirmed delivery.");
            Console.WriteLine("SHARE_MESSAGE_OK: glass search/editor, white input glyph, reversible spinner, clickable outer scrollbars, pencil editing, blue direct sending, durable single POST, unchanged navigation/drafts, stale dialog isolation and lost-ack protection");
        }
        finally
        {
            fixture.SearchHold?.TrySetResult(); fixture.SendHold?.TrySetResult();
            _dialogsView.ShareDialog.Close(true); _runtime.Api.BrowserTransport = transport;
            _dialogsView.ShareDialog.RecipientResults.AutoHideScrollBars = true;
            _chat.Page.Data.Inbox.RemovePending(77); _chat.Page.Data.Inbox.RemovePending(78);
            _chat.Page.Data.Recipient = selected; _chat.Page.Composer.Input.Text = input;
            _chat.Page.Data.Inbox.ClearDrafts(); foreach (var pair in drafts) _chat.Page.Data.Inbox.SetDraft(pair.Key, pair.Value);
            _chat.Page.Data.Inbox.ReplaceDialogs(conversations);
            _chat.Page.Data.SaveState(); _chat.Page.Composer.Refresh();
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
