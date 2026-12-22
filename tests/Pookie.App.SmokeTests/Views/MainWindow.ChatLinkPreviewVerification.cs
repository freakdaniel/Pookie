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
        var draft = _chat.Page.Composer.Input.Text;
        var originalTransport = _runtime.Api.BrowserTransport!;
        var transport = new ChatLinkPreviewFixture(originalTransport);
        var imagePath = Path.Combine(Path.GetTempPath(), "pookie-composer-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            _runtime.Api.BrowserTransport = transport;
            _chat.Page.Composer.Input.Text = "Текст";
            await WaitForLikedLayoutAsync(() => !_chat.Page.Composer.Surface.IsResizing && _chat.Page.Composer.Input.ActualWidth > 100);
            var compact = _chat.Page.Composer.Card.ActualHeight;
            var character = _chat.Page.Composer.Input.GetCharRectInWindow(0);
            var buttonCenter = _chat.Page.Composer.SendButton.Bounds.Y + _chat.Page.Composer.SendButton.Bounds.Height / 2;
            if (Math.Abs(character.Y + character.Height / 2 - buttonCenter) > 1.5)
                throw new InvalidOperationException($"Composer text is not vertically centred: text={character}, send={_chat.Page.Composer.SendButton.Bounds}, editor={_chat.Page.Composer.Input.Bounds}, viewport={_chat.Page.Composer.Input.TextViewportBounds}, padding={_chat.Page.Composer.Input.Padding}, line={_chat.Page.Composer.Input.DefaultLineHeight}");

            _chat.Page.Composer.Input.Text = "";
            ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("https://soundcloud.com/fix"));
            ((ITextInputClient)_chat.Page.Composer.Input).HandleTextInput(new("ture-profile"));
            if (_chat.Page.Composer.Input.Text != profileUrl) throw new InvalidOperationException("Pending recognition inserted spaces into a manually typed profile URL");
            if (_chat.Page.Composer.MusicEditor!.Count != 1 || !_chat.Page.Composer.Links[profileUrl].Loading || _chat.Page.Composer.Links[profileUrl].Label != "Ищу...")
                throw new InvalidOperationException("A pasted profile did not immediately become a loading link element");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chat-link-pending", _chat.Page.Composer.Card);
            _chat.Page.Composer.MusicRecognizeTimer.Stop(); await _chat.Page.Composer.RecognizeMusicAsync();
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.Links[profileUrl].Label == "Профиль из ссылки" && !_chat.Page.Composer.Surface.IsResizing);
            if (_chat.Page.Composer.Input.Text != profileUrl || _chat.Page.Music.Cache[profileUrl].User?.Id != 7 || Math.Abs(_chat.Page.Composer.Card.ActualHeight - compact) > 1)
                throw new InvalidOperationException($"Profile recognition changed the draft or grew a single-line composer: {compact}->{_chat.Page.Composer.Card.ActualHeight}");
            await WaitForLoginFrameAsync(); CaptureUiPreview("chat-link-profile", _chat.Page.Composer.Card);

            var count = transport.ProfileResolutions;
            _shell.OpenTopSearch(); _searchState.Query.Value = profileUrl;
            await WaitForLikedLayoutAsync(() => _shellControls.TopSearchBar.LinkLabel == "Профиль из ссылки" && !_shellControls.TopSearchBar.LinkTransitioning);
            if (transport.ProfileResolutions != count) throw new InvalidOperationException("Search and chat did not share their metadata request");
            CaptureUiPreview("search-link-profile", _shellControls.TopSearchBar); _shell.CloseTopSearch(clear: true);

            _chat.Page.Composer.Input.Text = missingUrl;
            _chat.Page.Composer.MusicRecognizeTimer.Stop(); await _chat.Page.Composer.RecognizeMusicAsync();
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.MusicEditor.Count == 0 && !_chat.Page.Composer.Surface.IsResizing);
            if (_chat.Page.Composer.Input.Text != missingUrl || !_chat.Page.Composer.Links[missingUrl].Failed)
                throw new InvalidOperationException("An unavailable link did not return to editable source text");
            CaptureUiPreview("chat-link-fallback", _chat.Page.Composer.Card);

            _shell.OpenTopSearch(); _searchState.Query.Value = missingUrl;
            await WaitForLikedLayoutAsync(() => !_shellControls.TopSearchBar.ShowsLink && _shell.TopSearchInput.Opacity == 1);
            if (_searchState.Query.Value != missingUrl) throw new InvalidOperationException("Search lost the unavailable source URL");
            CaptureUiPreview("search-link-fallback", _shellControls.TopSearchBar); _shell.CloseTopSearch(clear: true);

            _chat.Page.Composer.Input.Text = "";
            using (var image = typeof(MainWindow).Assembly.GetManifestResourceStream("Pookie.TestFixtures.Media.chat-small.png")!)
            {
                using var file = File.Create(imagePath);
                await image.CopyToAsync(file);
            }
            await _chat.Page.Composer.AddFilesAsync([imagePath]);
            await WaitForLikedLayoutAsync(() => _chat.Page.Composer.AttachmentPreview.Source != null && !_chat.Page.Composer.Surface.IsResizing);
            if (_chat.Page.Composer.AttachmentStrip.Bounds.X - _chat.Page.Composer.Card.Bounds.X < 12 || _chat.Page.Composer.AttachmentStrip.Bounds.Y - _chat.Page.Composer.Card.Bounds.Y < 10 ||
                _chat.Page.Composer.AttachmentStrip.Bounds.Right > _chat.Page.Composer.Card.Bounds.Right - 12 || _chat.Page.Composer.AttachmentPreview.Bounds.Bottom > _chat.Page.Composer.AttachButton.Bounds.Y)
                throw new InvalidOperationException("Attachment preview lacks inset space inside the composer corners");
            CaptureUiPreview("chat-attachment-insets", _chat.Page.Composer.Card);
            Console.WriteLine("CHAT_LINK_PREVIEWS_OK: profiles, shared search metadata, pending spinner, source fallback, centred text, stable single-line height and inset attachment preview");
        }
        finally
        {
            _runtime.Api.BrowserTransport = originalTransport;
            _chat.Page.Composer.ClearAttachments(); File.Delete(imagePath); _chat.Page.Composer.Input.Text = draft;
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
