using System.Text.RegularExpressions;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatInfoController
{
    internal static ChatInfoTab TabFor(MediaFile file)
    {
        if (file.AsFile) return ChatInfoTab.Files;
        if (file.Type.StartsWith("image/", StringComparison.Ordinal)) return ChatInfoTab.Photos;
        if (file.Type.StartsWith("video/", StringComparison.Ordinal)) return ChatInfoTab.Video;
        return ChatInfoTab.Files;
    }

    private static TextBlock DetailText(string text) => new TextBlock().Text(text).FontSize(13).TextWrapping(TextWrapping.Wrap).MaxHeight(40).TextTrimming(TextTrimming.CharacterEllipsis);

    internal async Task RenderAsync(ChatInfoTab kind, int offset = 0)
    {
        if (Data.Recipient == null || Data.History == null || Library is not { } library) return;
        var oldKind = ActiveTab; ActiveTab = kind;
        MediaPill?.Select((int)kind);
        if (offset == 0)
        {
            ClearPreviews();
            views.CompactRows.RemoveAll(row => library.Children.Contains(row.Root));
            library = Library = new StackPanel().Vertical().Spacing(4);
            MediaTransition.Show(library, (int)kind >= ((int?)oldKind ?? -1) ? 1 : -1);
        }
        var peer = Data.Recipient.Id;
        var revision = Data.Revision;
        var generation = ++Generation;
        bool Current() => revision == Data.Revision && generation == Generation && Library == library;
        if (offset != 0)
        {
            if (MediaEmpty != null) library.Remove(MediaEmpty);
            if (MediaMore != null) library.Remove(MediaMore);
        }
        MediaEmpty = MediaMore = null;
        var loading = new LoadingSpinner().Width(24).Height(24).IsActive(true).CenterHorizontal().Margin(0, 24);
        library.Add(loading);
        ChatMessage[] messages; Dictionary<string, MediaFile[]> metadata;
        var store = Data.History; var token = Data.ReadToken();
        try
        {
            messages = await store.MediaMessagesAsync(peer, offset, token);
            metadata = await store.MediaMetadataAsync(peer, token);
        }
        finally { loading.IsActive = false; library.Remove(loading); }
        if (!Current()) return;
        var tiles = new List<FrameworkElement>();
        foreach (var message in messages)
        {
            var text = ChatProtocol.Project(message, Data.AccountId, peer).Text;
            if (kind == ChatInfoTab.Music)
            {
                foreach (var url in ChatMusicLink.Find(text).Distinct())
                {
                    LibraryItem item;
                    try { item = await Music.ResolveAsync(url); }
                    catch (Exception error) when (error is HttpRequestException or SoundCloudException) { continue; }
                    if (!Current()) return;
                    AddMusicRow(library, messages, item, url);
                }
            }
            else if (kind == ChatInfoTab.Links) AddLinks(library, text);
            else if (ChatMediaReference.Parse(message.Body) != null)
                AddFiles(library, tiles, kind, message, peer, metadata.GetValueOrDefault(message.Id));
        }
        if (tiles.Count > 0)
        {
            var gallery = new Grid().Columns("*,*,*").Rows(string.Join(",", Enumerable.Repeat("94", (tiles.Count + 2) / 3))).Spacing(4);
            for (var i = 0; i < tiles.Count; i++) gallery.Add(tiles[i].Row(i / 3).Column(i % 3));
            library.Add(gallery);
        }
        if (library.Children.Count == 0)
            library.Add(MediaEmpty = new StackPanel().Vertical().Spacing(12).Margin(8, 30).Children(
                Icons.View(kind == ChatInfoTab.Music ? "music-notes" : kind == ChatInfoTab.Photos ? "image" : "file", 36, TextAppearance.MutedIcon).CenterHorizontal(),
                new TextBlock().Text(UiText.Get("common.empty")).FontSize(15).SemiBold().CenterHorizontal(),
                new TextBlock().Text(UiText.Get("chats.attachments.emptyDescription")).FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).CenterHorizontal()));
        if (messages.Length == 50)
            library.Add(MediaMore = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.showMore")).FontSize(12),
                () => app.Run(() => RenderAsync(kind, offset + messages.Length)), TrackButtons.Text, 34));
    }

    private void AddMusicRow(StackPanel library, ChatMessage[] messages, LibraryItem item, string url)
    {
        if (item.Track is { Id: > 0 } track)
        {
            var row = views.Compact(_ => app.Run(() => Music.PlayLibraryAsync(url, messages)), () => app.Run(() => Music.OpenUrlAsync(url)), true);
            views.Bind(row, track, true); library.Add(row.Root);
        }
        else if (item.Playlist != null)
        {
            library.Add(TrackButtons.Action(new Grid().Columns("32,*").Rows("*").Spacing(10).Children(
                Icons.View("queue", 25, TextAppearance.MutedIcon).Center().Column(0), new StackPanel().Vertical().Spacing(3).CenterVertical().Column(1).Children(
                    new TextBlock().Text(item.Title).FontSize(13).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis),
                    new TextBlock().Text(UiText.Get("common.playlist")).FontSize(11).Foreground(TextAppearance.Secondary))),
                () => app.Run(() => Music.OpenUrlAsync(url)), TrackButtons.Text, 58).Padding(8, 0));
        }
    }

    private void AddLinks(StackPanel library, string text)
    {
        foreach (Match match in UrlPattern().Matches(text))
        {
            var link = match.Value;
            library.Add(TrackButtons.Action(DetailText(link), () => shell.External(link, () => ui.ThreadStatus.Value = UiText.Get("links.openFailed")), TrackButtons.Text, 48).Padding(8, 0));
        }
    }

    private void AddFiles(StackPanel library, List<FrameworkElement> tiles, ChatInfoTab kind,
        ChatMessage message, long peer, MediaFile[]? metadata)
    {
        var summary = Attachments.Cache.SummaryFor(message, peer);
        var files = summary?.Files ?? metadata;
        if (files == null)
        {
            tiles.Add(CreatePreview(message, peer, -1, null, UiText.Get("chats.attachment.label"), library));
            return;
        }
        for (var index = 0; index < files.Length; index++)
        {
            var file = files[index];
            if (TabFor(file) != kind) continue;
            if (kind == ChatInfoTab.Photos || kind == ChatInfoTab.Video)
            {
                var photo = Attachments.Cache.Photo(ChatMediaCache.Key(message, peer), index)?.Source ?? summary?.Photos?.ElementAtOrDefault(index)?.Source;
                tiles.Add(CreatePreview(message, peer, index, photo, file.Name, library)); continue;
            }
            library.Add(TrackButtons.Action(new Grid().Columns("32,*").Rows("*").Spacing(10).Children(
                Icons.View("file", 24, TextAppearance.MutedIcon).Center().Column(0),
                DetailText(file.Name).Column(1).CenterVertical()), () => app.Run(() => ui.Jump(peer, message.Id)), TrackButtons.Text, 56).Padding(8, 0));
        }
    }

    [GeneratedRegex(@"https?://[^\s<>]+")]
    private static partial Regex UrlPattern();
}
