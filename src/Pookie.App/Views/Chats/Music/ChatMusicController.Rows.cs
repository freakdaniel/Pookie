using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;
using System.Runtime.CompilerServices;

namespace Pookie.App;

internal sealed partial class ChatMusicController
{
    internal readonly ConditionalWeakTable<Grid, ChatMusicView> Rows = new();

    internal bool Bind(ChatBubbleRow bubble)
    {
        var message = bubble.Message!; var body = Pookie.App.Messages.ChatProtocol.Project(message, Data.AccountId, Data.Recipient?.Id ?? 0).Text; var urls = ChatMusicLink.Find(body); if (urls.Length == 0) return false;
        bubble.Attachments.IsVisible = true; bubble.Body.Text = ChatMusicLink.Caption(body, urls); bubble.Body.IsVisible = bubble.Body.Text.Length > 0;
        var group = new ChatMusicGroup(urls, $"chat:{Data.AccountId}:{Data.Recipient?.Id}:message:{message.Id}", Data.Recipient?.Username);
        UpdateMentions(bubble, urls);
        if (urls.Length > 1) { BindCompact(bubble, group); return true; }
        bubble.SetMusicLayout();
        var revision = Data.Revision;
        foreach (var url in urls)
        {
            ChatMusicView view = null!;
            var row = new LikedTrackRow(_ => app.Run(() => PlayAsync(view)),
                _ => app.Run(() => OpenItemAsync(view)), track => app.Run(() => catalog.ToggleLike(track)),
                track => app.Run(() => catalog.ToggleRepost(track)), track => app.Run(() => catalog.AddToPlaylist(track)),
                (_, fraction) => app.Run(() => SeekAsync(view, fraction)), catalog.Covers.ArtworkLayer, glass: true, share: catalog.Sharing().OpenTrack);
            view = new ChatMusicView(row) { Group = group }.Initialize();
            if (bubble.Body.IsVisible && url == urls[^1]) view.Margin = new Thickness(0, 0, 0, 12);
            view.IsCurrent = () => !app.Disposed() && revision == Data.Revision && bubble.Attachments.IsAncestorOf(view) && Rows.TryGetValue(row.Root, out _);
            Rows.Add(row.Root, view); bubble.Attachments.Add(view);
            row.Title.Cursor = CursorType.Hand;
            row.Title.MouseDown += args => { if (args.Button == MouseButton.Left) { args.Handled = true; app.Run(() => OpenItemAsync(view)); } };
            if (Cache.TryGetValue(url, out var cached)) Apply(view, cached);
            app.Run(async () =>
            {
                try
                {
                    var item = view.Item ?? await ResolveAsync(url);
                    if (!view.IsCurrent()) return;
                    if (view.Item == null) { BeginChange(bubble); Apply(view, item); }
                    UpdateMentions(bubble, urls);
                    var artwork = catalog.Artwork.GetCollectionArtworkAsync(item);
                    var track = view.PreviewTrack;
                    if (item.Playlist is { TrackCount: > 0 } && track == null)
                    {
                        var detail = catalog.State.Details.GetValueOrDefault(item.Key) ?? await app.Api.GetCollectionDetailAsync(item, Data.ReadToken());
                        if (!view.IsCurrent()) return;
                        catalog.State.Details[item.Key] = detail;
                        view.PreviewTrack = detail.Tracks.Tracks.FirstOrDefault(); Refresh(view);
                    }
                    var image = await artwork;
                    await view.WaveformLoad;
                    if (view.IsCurrent()) { catalog.Covers.SetCollectionArtwork(row.Cover, item, image, finished: true); UpdateMentions(bubble, urls); view.Loading.Show(); }
                    if (image != null && url == urls[0])
                    {
                        var backdrop = await Task.Run(() => ArtworkBackdrop.Create(image), app.Lifetime);
                        if (view.IsCurrent()) bubble.ShowMusicBackdrop(backdrop);
                    }
                }
                catch (OperationCanceledException) { }
                catch
                {
                    if (!view.IsCurrent()) return;
                    if (view.Item != null) catalog.Covers.SetCollectionArtwork(row.Cover, view.Item, finished: true);
                    else { row.Title.Text = UiText.Get("share.item.trackOrPlaylist"); row.Author.Text = UiText.Get("media.preview.loadFailed"); catalog.Covers.SetCardArtwork(row.Cover, null, null, finished: true); }
                }
                finally { if (view.IsCurrent()) view.Loading.Show(); }
            });
        }
        return true;
    }

    private void Apply(ChatMusicView view, LibraryItem item)
    {
        view.Item = item;
        view.PreviewTrack = item.Track ?? item.Playlist?.Tracks.FirstOrDefault(track => track.Id > 0 && !string.IsNullOrEmpty(track.Title));
        Refresh(view);
        catalog.Covers.SetCollectionArtwork(view.Row.Cover, item);
    }

    internal void RefreshRows()
    { foreach (var (_, view) in Rows) if (view.IsCurrent()) Refresh(view); }

    private void Refresh(ChatMusicView view)
    {
        if (view.Item is not { } item) return;
        var row = view.Row;
        var selected = item.Playlist != null ? audio.Current() != null && audio.Queue.Context?.Key == item.Key : audio.Current()?.Id == item.Track?.Id;
        var track = item.Playlist != null && selected ? audio.Current() : view.PreviewTrack;
        if (track != null && !ReferenceEquals(row.Track, track))
        {
            row.Bind(track); catalog.Covers.SetCollectionArtwork(row.Cover, item);
            var loading = view.WaveformLoad = views.Waveform(row, track);
            app.Run(() => loading);
        }
        row.Title.Text = item.Title;
        if (item.Playlist is { } playlist)
        {
            row.Author.Text = UiText.Compose($"{(item.IsAlbum ? UiText.Get("common.album") : UiText.Get("common.playlist"))} · {playlist.TrackCount} {UiText.Plural(playlist.TrackCount, "collection.track")} · {playlist.User?.Username ?? item.Subtitle}");
            row.SetCollectionContext(track == null ? UiText.Get("playlist.tracks.noneAvailable") : track.Author + " — " + track.Title);
            row.Refresh(selected, audio.Playing.Value, false, false, selected ? audio.Position() : 0);
        }
        else { row.SetCollectionContext(null); views.RefreshRow(row); }
    }

    private async Task OpenItemAsync(ChatMusicView view)
    {
        if (!view.IsCurrent() || view.Item is not { } item) return;
        if (item.Track is { } track) await catalog.OpenTrack(track); else await catalog.OpenItem(item);
    }

    private async Task PlayAsync(ChatMusicView view)
    {
        if (!view.IsCurrent() || view.Item is not { } item) return;
        if (item.Playlist != null) { await audio.PlayCollection(item); return; }
        if (item.Track is not { } track) return;
        if (audio.Current()?.Id == track.Id) { await audio.Toggle(); return; }
        audio.StartQueue(new(view.Group.Key, UiText.Compose($"{UiText.Get("chats.contact.titlePrefix")}{view.Group.Name}"), UiText.Get("queue.source.chat")), [track], track, 0);
        await audio.Play(track);
    }

    private async Task SeekAsync(ChatMusicView view, double fraction)
    {
        if (!view.IsCurrent() || view.Item == null) return;
        if (view.Item.Playlist != null ? audio.Queue.Context?.Key != view.Item.Key || audio.Current() == null : audio.Current()?.Id != view.Item.Track?.Id)
            await PlayAsync(view);
        if (!view.IsCurrent() || audio.Current()?.Id != view.Row.Track?.Id || !audio.Ready()) return;
        audio.Seek(fraction);
    }

    internal void RefreshPosition(long trackId, double seconds)
    {
        foreach (var (_, view) in Rows)
            if (view.IsCurrent() && view.Row.Track?.Id == trackId && view.Item is { } item &&
                (item.Playlist != null ? audio.Queue.Context?.Key == item.Key : item.Track?.Id == trackId))
                view.Row.RefreshPosition(true, seconds);
    }

    internal void Release(Grid grid)
    {
        if (Rows.Remove(grid, out var music))
        {
            music.Row.Reset();
            music.Item = null;
        }
        if (CompactRows.TryGetValue(grid, out var compact))
        {
            views.Bind(compact.Row, null, true);
            views.CompactRows.Remove(compact.Row);
            CompactRows.Remove(grid);
        }
    }
}
