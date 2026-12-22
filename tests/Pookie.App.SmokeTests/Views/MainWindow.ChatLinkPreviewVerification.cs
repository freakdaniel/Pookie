using Aprillz.MewUI;
using System.Text.Json;
using Pookie.SoundCloud;
using Aprillz.MewUI.Input;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatLinkPreviewsAsync()
    {
        const string profileUrl = "https://soundcloud.com/fixture-profile";
        const string missingUrl = "https://soundcloud.com/fixture/missing-link";
        var draft = chats.Composer.Input.Text;
        var originalTransport = api.BrowserTransport!;
        var transport = new ChatLinkPreviewFixture(originalTransport);
        var imagePath = Path.Combine(Path.GetTempPath(), "pookie-composer-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            api.BrowserTransport = transport;
            chats.Composer.Input.Text = "Текст";
            await WaitForLikedLayoutAsync(() => !chats.Composer.Surface.IsResizing && chats.Composer.Input.ActualWidth > 100);
            var compact = chats.Composer.Card.ActualHeight;
            var character = chats.Composer.Input.GetCharRectInWindow(0);
            var buttonCenter = chats.Composer.SendButton.Bounds.Y + chats.Composer.SendButton.Bounds.Height / 2;
            if (Math.Abs(character.Y + character.Height / 2 - buttonCenter) > 1.5)
                throw new InvalidOperationException($"Composer text is not vertically centred: text={character}, send={chats.Composer.SendButton.Bounds}, editor={chats.Composer.Input.Bounds}, viewport={chats.Composer.Input.TextViewportBounds}, padding={chats.Composer.Input.Padding}, line={chats.Composer.Input.DefaultLineHeight}");

            chats.Composer.Input.Text = "";
            ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("https://soundcloud.com/fix"));
            ((ITextInputClient)chats.Composer.Input).HandleTextInput(new("ture-profile"));
            if (chats.Composer.Input.Text != profileUrl) throw new InvalidOperationException("Pending recognition inserted spaces into a manually typed profile URL");
            if (chats.Composer.MusicEditor!.Count != 1 || !chats.Composer.Links[profileUrl].Loading || chats.Composer.Links[profileUrl].Label != "Ищу...")
                throw new InvalidOperationException("A pasted profile did not immediately become a loading link element");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chat-link-pending", chats.Composer.Card);
            chats.Composer.MusicRecognizeTimer.Stop(); await chats.Composer.RecognizeMusicAsync();
            await WaitForLikedLayoutAsync(() => chats.Composer.Links[profileUrl].Label == "Профиль из ссылки" && !chats.Composer.Surface.IsResizing);
            if (chats.Composer.Input.Text != profileUrl || chats.Music.Cache[profileUrl].User?.Id != 7 || Math.Abs(chats.Composer.Card.ActualHeight - compact) > 1)
                throw new InvalidOperationException($"Profile recognition changed the draft or grew a single-line composer: {compact}->{chats.Composer.Card.ActualHeight}");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chat-link-profile", chats.Composer.Card);

            var count = transport.ProfileResolutions;
            OpenTopSearch(); query.Value = profileUrl;
            await WaitForLikedLayoutAsync(() => topSearchBar.LinkLabel == "Профиль из ссылки" && !topSearchBar.LinkTransitioning);
            if (transport.ProfileResolutions != count) throw new InvalidOperationException("Search and chat did not share their metadata request");
            CaptureUiPreview("search-link-profile", topSearchBar); CloseTopSearch(clear: true);

            chats.Composer.Input.Text = missingUrl;
            chats.Composer.MusicRecognizeTimer.Stop(); await chats.Composer.RecognizeMusicAsync();
            await WaitForLikedLayoutAsync(() => chats.Composer.MusicEditor.Count == 0 && !chats.Composer.Surface.IsResizing);
            if (chats.Composer.Input.Text != missingUrl || !chats.Composer.Links[missingUrl].Failed)
                throw new InvalidOperationException("An unavailable link did not return to editable source text");
            CaptureUiPreview("chat-link-fallback", chats.Composer.Card);

            OpenTopSearch(); query.Value = missingUrl;
            await WaitForLikedLayoutAsync(() => !topSearchBar.ShowsLink && topSearchInput.Opacity == 1);
            if (query.Value != missingUrl) throw new InvalidOperationException("Search lost the unavailable source URL");
            CaptureUiPreview("search-link-fallback", topSearchBar); CloseTopSearch(clear: true);

            chats.Composer.Input.Text = "";
            using (var image = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media.chat-small.png")!)
            {
                using var file = File.Create(imagePath);
                await image.CopyToAsync(file);
            }
            await chats.Composer.AddFilesAsync([imagePath]);
            await WaitForLikedLayoutAsync(() => chats.Composer.AttachmentPreview.Source != null && !chats.Composer.Surface.IsResizing);
            if (chats.Composer.AttachmentStrip.Bounds.X - chats.Composer.Card.Bounds.X < 12 || chats.Composer.AttachmentStrip.Bounds.Y - chats.Composer.Card.Bounds.Y < 10 ||
                chats.Composer.AttachmentStrip.Bounds.Right > chats.Composer.Card.Bounds.Right - 12 || chats.Composer.AttachmentPreview.Bounds.Bottom > chats.Composer.AttachButton.Bounds.Y)
                throw new InvalidOperationException("Attachment preview lacks inset space inside the composer corners");
            CaptureUiPreview("chat-attachment-insets", chats.Composer.Card);
            Console.WriteLine("CHAT_LINK_PREVIEWS_OK: profiles, shared search metadata, pending spinner, source fallback, centred text, stable single-line height and inset attachment preview");
        }
        finally
        {
            api.BrowserTransport = originalTransport;
            chats.Composer.ClearAttachments(); File.Delete(imagePath); chats.Composer.Input.Text = draft;
        }
    }

    private sealed class ChatLinkPreviewFixture(ISoundCloudTransport inner) : ISoundCloudBrowserTransport
    {
        internal int ProfileResolutions;
        public Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken token = default)
        {
            if (uri.AbsolutePath == "/resolve" && Uri.UnescapeDataString(uri.Query).Contains("fixture-profile", StringComparison.Ordinal))
            {
                ProfileResolutions++;
                return Task.FromResult(JsonDocument.Parse("""{"kind":"user","id":7,"username":"Профиль из ссылки"}"""));
            }
            if (uri.AbsolutePath == "/resolve" && Uri.UnescapeDataString(uri.Query).Contains("missing-link", StringComparison.Ordinal))
                return Task.FromException<JsonDocument>(new SoundCloudException("Ссылка недоступна", 404));
            return inner.GetJsonAsync(uri, token);
        }
        public Task<JsonDocument> RequestChatAsync(ChatRequest request, CancellationToken token = default) => inner.RequestChatAsync(request, token);
        public Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken token = default) => inner.ReadTrackAsync(request, token);
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken token = default) => inner.SetLikedAsync(userId, trackId, liked, token);
    }
}
