using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatComposerController
{
    internal ChatMusicEditor? MusicEditor;
    internal readonly DispatcherTimer MusicRecognizeTimer = new(TimeSpan.FromMilliseconds(200));
    private string? MusicDraft;
    private long MusicDraftRevision = -1, MusicRecognition;
    internal readonly Dictionary<string, LinkPreviewData> Links = new(StringComparer.Ordinal);

    internal void InsertMusicLink(string url)
    {
        Input.Text = ChatComposerPolicy.AppendLink(Input.Text, url);
        Input.CaretPosition = Input.Text.Length;
        Input.Focus();
    }

    internal bool InsertEmoji(string value)
    {
        if (MusicEditor != null)
        {
            if (!MusicEditor.InsertText(value, ChatRequest.MaxBodyLength)) return false;
        }
        else
        {
            if (!ChatEmojiCatalog.Fits(Input.Text, Input.SelectionLength, value, ChatRequest.MaxBodyLength)) return false;
            Input.ReplaceSelection(value);
        }

        Input.Focus();
        return true;
    }

    private void InitializeChatMusicEditor()
    {
        MusicEditor = new(Input, url => app.Run(() => ui.OpenMusicUrl(url)));
        MusicRecognizeTimer.Tick += () => { MusicRecognizeTimer.Stop(); app.Run(RecognizeMusicAsync); };
    }

    private void RefreshChatMusicComposer()
    {
        if (MusicEditor == null || MusicDraft == Input.Text && MusicDraftRevision == Data.Revision) return;
        MusicDraft = Input.Text; MusicDraftRevision = Data.Revision; ++MusicRecognition;
        MusicRecognizeTimer.Stop(); UpdateChatMusicChips();
        if (Data.Recipient != null && SoundCloudLinks.Find(Input.Text).Any(url => !Links.ContainsKey(url) || Links[url].Loading)) MusicRecognizeTimer.Start();
    }

    private void UpdateChatMusicChips()
    {
        var urls = SoundCloudLinks.Find(Input.Text);
        foreach (var old in Links.Keys.Except(urls).ToArray()) Links.Remove(old);
        var links = urls.Select(url => Links.TryGetValue(url, out var state) ? state :
            ui.MusicCache.TryGetValue(url, out var item) && (catalog.Artwork.CachedCollectionArtwork(item) != null || ArtworkLoader.CollectionArtworkUrl(item) == null)
                ? new LinkPreviewData(url, item.Title, catalog.Artwork.CachedCollectionArtwork(item)) : LinkPreviewData.Pending(url)).ToArray();
        foreach (var link in links) Links[link.Url] = link;
        MusicEditor?.Update(links);
    }

    internal async Task RecognizeMusicAsync()
    {
        if (Data.Recipient == null || app.User() == null || Data.AccountLifetime == null || Sending) return;
        var generation = MusicRecognition; var account = Data.AccountId; var revision = Data.Revision;
        bool Current() => !app.Disposed() && account == Data.AccountId && revision == Data.Revision && generation == MusicRecognition;
        var token = Data.ReadToken();
        foreach (var url in SoundCloudLinks.Find(Input.Text))
        {
            if (Links.TryGetValue(url, out var known) && !known.Loading) continue;
            try
            {
                var (item, cover) = await catalog.Preview(url, token);
                if (!Current()) return;
                ui.CacheMusic(url, item);
                Links[url] = new(url, item.Title, cover);
                UpdateChatMusicChips();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
            {
                if (!Current()) return;
                Links[url] = LinkPreviewData.Missing(url); UpdateChatMusicChips();
                Pookie.Logging.AppLog.For("Pookie.Links").Debug(error, "Не удалось распознать ссылку в сообщении");
            }
        }
    }

    internal void ClearMusicCache()
    {
        Links.Clear();
        MusicRecognizeTimer.Stop();
        ++MusicRecognition;
        MusicDraft = null;
        MusicEditor?.Update([]);
    }
}
