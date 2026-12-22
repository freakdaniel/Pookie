using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;
using System.Runtime.CompilerServices;

namespace Pookie.App;

internal sealed partial class ChatMusicController
{
    internal readonly ConditionalWeakTable<Grid, ChatCompactMusicView> CompactRows = new();
    private long PlaybackRequest;

    private void UpdateMentions(ChatBubbleRow bubble, string[] urls)
    {
        if (bubble.Body.UpdateMusic(urls.Where(url => bubble.Body.Text.Contains(url, StringComparison.Ordinal)).Select(url =>
        {
            if (!Cache.TryGetValue(url, out var item)) return new LinkPreviewData(url, UiText.Get("collection.trackLabel.one"), null);
            var view = bubble.Attachments.Children.OfType<ChatCompactMusicView>().FirstOrDefault(view => view.Url == url);
            return new LinkPreviewData(url, item.Title, view?.Row.Cover.Source as ImageSource ?? catalog.Artwork.CachedCollectionArtwork(item));
        }).ToArray()))
            BeginChange(bubble);
    }

    private void BeginChange(ChatBubbleRow bubble)
    {
        if (!bubble.Attachments.Children.OfType<FrameworkElement>().Any(child => child.ActualWidth > 0)) return;
        bubble.FollowMediaResize = ui.AtBottom(); bubble.Content.AnimateMediaChange();
    }

    private void BindCompact(ChatBubbleRow bubble, ChatMusicGroup group)
    {
        bubble.SetCompactMusicLayout();
        var revision = Data.Revision;
        var artwork = new List<Task<ImageSource?>>();
        foreach (var url in group.Urls)
        {
            ChatCompactMusicView view = null!;
            var row = views.Compact(_ => app.Run(() => PlayCompactAsync(view)),
                () => { if (view.IsCurrent()) app.Run(() => OpenUrlAsync(url)); }, false);
            view = new(row, group, url);
            view.Initialize();
            if (bubble.Body.IsVisible && url == group.Urls[^1]) view.Margin = new Thickness(0, 0, 0, 12);
            view.IsCurrent = () => !app.Disposed() && revision == Data.Revision && bubble.Attachments.IsAncestorOf(view) && CompactRows.TryGetValue(row.Root, out _);
            CompactRows.Add(row.Root, view); bubble.Attachments.Add(view);
            void Apply(LibraryItem item)
            {
                BeginChange(bubble);
                view.Item = item;
                views.Bind(row, item.Track ?? new SoundCloudTrack { Title = item.Title }, false);
                if (item.Playlist is { } playlist)
                {
                    row.Title.Text = item.Title;
                    row.Author.Text = UiText.Compose($"{(item.IsAlbum ? UiText.Get("common.album") : UiText.Get("common.playlist"))} · {playlist.TrackCount} {UiText.Plural(playlist.TrackCount, "collection.track")}");
                    row.Duration.Text = ""; row.Like.IsVisible = false;
                }
                UpdateMentions(bubble, group.Urls);
            }
            if (Cache.TryGetValue(url, out var cached)) Apply(cached);
            async Task<ImageSource?> Load()
            {
                try
                {
                    var item = view.Item ?? await ResolveAsync(url);
                    if (!view.IsCurrent()) return null;
                    if (view.Item == null) Apply(item);
                    var image = await views.LoadCompactArt(row, ArtworkLoader.CollectionArtworkUrl(item),
                        item.Track != null ? Icons.MissingTrackArtwork : "music-notes");
                    if (!view.IsCurrent()) return null;
                    UpdateMentions(bubble, group.Urls);
                    return image;
                }
                catch (OperationCanceledException) { return null; }
                catch
                {
                    if (!view.IsCurrent()) return null;
                    row.Title.Text = UiText.Get("share.item.trackOrPlaylist"); row.Author.Text = UiText.Get("media.preview.loadFailed");
                    catalog.Covers.SetCardArtwork(row.Cover, null, null, finished: true);
                }
                finally { if (view.IsCurrent()) view.Loading.Show(); }
                return null;
            }
            artwork.Add(Load());
        }
        var current = ((ChatCompactMusicView)bubble.Attachments.Children[0]).IsCurrent;
        app.Run(async () =>
        {
            var covers = (await Task.WhenAll(artwork)).OfType<ImageSource>().ToArray();
            if (!current() || covers.Length == 0) return;
            var backdrop = await Task.Run(() => ArtworkBackdrop.CreateMixed(covers, visibility: .55), app.Lifetime);
            if (current()) bubble.ShowMusicBackdrop(backdrop);
        });
    }

    private async Task PlayCompactAsync(ChatCompactMusicView view)
    {
        if (await SelectCompactAsync(view) is not { } selection) return;
        if (selection.Toggle) await audio.Toggle();
        else await audio.Play(selection.Track);
    }

    internal async Task<(SoundCloudTrack Track, bool Toggle)?> SelectCompactAsync(ChatCompactMusicView view)
    {
        if (!view.IsCurrent() || view.Item == null) return null;
        var request = ++PlaybackRequest;
        var sourceVersion = audio.Queue.SourceVersion; var generation = audio.Generation();
        // Resolve every attachment before starting, retaining message order rather than load order.
        var items = await Task.WhenAll(view.Group.Urls.Select(async url =>
        {
            try
            {
                var item = await ResolveAsync(url);
                if (item.Track is { } track) return (Url: url, Tracks: new[] { track });
                var detail = catalog.State.Details.GetValueOrDefault(item.Key) ?? await app.Api.GetCollectionDetailAsync(item, Data.ReadToken());
                if (view.IsCurrent()) catalog.State.Details[item.Key] = detail;
                return (Url: url, Tracks: detail.Tracks.Tracks);
            }
            catch (OperationCanceledException) { return (Url: url, Tracks: Array.Empty<SoundCloudTrack>()); }
            catch { return (Url: url, Tracks: Array.Empty<SoundCloudTrack>()); }
        }));
        if (!view.IsCurrent() || request != PlaybackRequest || sourceVersion != audio.Queue.SourceVersion || generation != audio.Generation()) return null;
        var entries = items.SelectMany(item => item.Tracks.Select(track => (item.Url, Track: track)));
        if (ChatMusicSelection.Create(view.Url, entries) is not { } selection) return null;
        var (tracks, selectedIndex) = selection;
        var selected = selection.Selected;
        if (audio.Queue.Context?.Key == view.Group.Key && audio.Queue.Snapshot.Source.Select(entry => entry.Track.Id).SequenceEqual(tracks.Select(track => track.Id)))
        {
            var entry = audio.Queue.Snapshot.Source[selectedIndex];
            if (audio.Queue.Current?.EntryId == entry.EntryId) return (selected, true);
            if (audio.Queue.Select(entry.EntryId) != null) { audio.RefreshQueue(); return (selected, false); }
        }
        audio.StartQueue(new(view.Group.Key, UiText.Compose($"{UiText.Get("chats.attachments.fromContact")}{view.Group.Name}"), UiText.Get("queue.source.messageAttachments")), tracks, selected, selectedIndex);
        return (selected, false);
    }

    internal async Task PlayLibraryAsync(string selected, IEnumerable<ChatMessage> messages)
    {
        if (Data.Recipient is not { } peer) return;
        var revision = Data.Revision;
        var urls = messages.SelectMany(m => ChatMusicLink.Find(ChatProtocol.Project(m, Data.AccountId, peer.Id).Text)).Distinct().ToArray();
        var items = new List<(string Url, SoundCloudTrack Track)>();
        foreach (var url in urls)
        {
            var item = await ResolveAsync(url);
            if (revision != Data.Revision) return;
            if (item.Track is { } track) items.Add((url, track));
            else if (item.Playlist != null)
            {
                var detail = await app.Api.GetCollectionDetailAsync(item, Data.ReadToken());
                items.AddRange(detail.Tracks.Tracks.Select(t => (url, t)));
            }
        }
        if (revision != Data.Revision || ChatMusicSelection.Create(selected, items) is not { } selection) return;
        audio.StartQueue(new($"chat-library:{peer.Id}",
            UiText.Compose($"{UiText.Get("chats.music.fromContact")}{peer.Username}"), UiText.Get("chats.attachments.heading")),
            selection.Tracks, selection.Selected, selection.Index);
        await audio.Play(selection.Selected);
    }
}
