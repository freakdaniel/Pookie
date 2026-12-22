using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Messages;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ChatMusicController
{
    internal ModalDialog Dialog = null!;
    internal DialogSearchField Field = null!;
    internal TextBox Search => Field.Input;
    private readonly ObservableValue<SearchSection> Section = new(SearchSection.Tracks);
    internal LibraryLoadingView Loading = null!;
    private ScrollViewer Scroll = null!;
    internal Image EmptyArt = null!;
    private TextBlock Status = null!;
    internal StackPanel Choices = null!;
    private CancellationTokenSource? Request;
    private long Generation;
    internal FrameworkElement BuildPicker()
    {
        Field = new DialogSearchField(UiText.Get("search.track.placeholder"), TextAppearance.MutedIcon);
        Search.OnTextChanged(_ => { if (Dialog.IsOpen) app.Run(() => SearchAsync(debounce: true)); });
        Search.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; app.Run(() => SearchAsync()); } });
        var tabs = new StackPanel().Horizontal().Spacing(24).Children(
            SectionTabs.Create(UiText.Get("common.tracks"), Section, SearchSection.Tracks, () => SelectSection(SearchSection.Tracks), animateSelection: false),
            SectionTabs.Create(UiText.Get("library.playlists"), Section, SearchSection.Playlists, () => SelectSection(SearchSection.Playlists), animateSelection: false));
        EmptyArt = new Image().Source(ImageSource.FromResource<ChatMusicController>("Pookie.App.Assets.Stickle.route.png"))
            .Width(104).Height(100).StretchMode(Stretch.Uniform).CenterHorizontal().IsVisible(false);
        Status = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).CenterHorizontal()
            .TextWrapping(TextWrapping.Wrap).TextAlignment(TextAlignment.Center);
        var empty = new StackPanel().Vertical().Spacing(10).CenterVertical().IsHitTestVisible(false)
            .Children(EmptyArt, Status);
        Choices = new StackPanel().Vertical().Spacing(8);
        Scroll = new ScrollViewer().Content(Choices).Background(Color.Transparent).BorderThickness(0).Padding(0);
        Loading = views.Loading(new Grid().Columns("*").Rows("*").Children(Scroll, empty));
        Loading.FadeInSkeleton = true;
        Loading.Skeleton.PlaylistRows = true;
        var content = new Grid().Columns("*").Rows("Auto,Auto,*").Spacing(16).Margin(24).Children(
            tabs, Field.Row(1), Loading.Root.ClipToBounds().Row(2));
        var card = TrackDialogChrome.MatteBody(content).Width(PlaylistDialogContent.PreferredWidth).Height(PlaylistDialogContent.MaximumBodyHeight);
        var close = TrackButtons.Icon(Icons.View("x", 20), ClosePicker, TrackButtons.Glass).Top().Hint(UiText.Get("common.close"));
        ((MaterialTrackButton)close).UseLightGlassFinish();
        Dialog = new ModalDialog(card, Search, close, staticBackdrop: true, cacheTransition: true,
            backdropTint: TrackDialogChrome.MatteTint)
        { DismissRequested = ClosePicker };
        return Dialog;
    }

    internal Task OpenPickerAsync()
    {
        if (!ui.CanAttach() || Dialog.IsOpen) return Task.CompletedTask;
        ui.PreparePicker();
        Section.Value = SearchSection.Tracks;
        Field.PlaceholderLabel.Text = UiText.Get("search.track.placeholder");
        Search.Text = "";
        Dialog.Show();
        return SearchAsync();
    }

    private void SelectSection(SearchSection section)
    {
        Section.Value = section;
        Field.PlaceholderLabel.Text = section == SearchSection.Tracks ? UiText.Get("search.track.placeholder") : UiText.Get("search.playlist.placeholder");
        app.Run(() => SearchAsync());
    }

    private void CancelSearch()
    {
        ++Generation;
        Request?.Cancel();
        Request?.Dispose();
        Request = null;
    }

    internal void ClosePicker()
    {
        Dialog?.Close(immediate: app.Disposed());
        CancelSearch();
        Choices?.Clear();
        Loading?.SetLoading(false);
        Field?.Glyph.SetLoading(false);
    }

    internal async Task SearchAsync(bool debounce = false)
    {
        if (!Dialog.IsOpen || app.User() is not { } account || Data.Recipient == null) return;
        CancelSearch();
        Scroll.SetScrollOffsets(0, 0);
        Choices.Clear();
        Choices.IsEnabled = true;
        Status.Text = "";
        EmptyArt.IsVisible = false;
        Loading.SetLoading(true);
        Field.Glyph.SetLoading(Search.Text.Trim().Length > 0);
        Dialog.InvalidateTransitionSnapshot();
        Request = CancellationTokenSource.CreateLinkedTokenSource(Data.ReadToken());
        var token = Request.Token;
        var generation = Generation;
        var peer = Data.Recipient.Id;
        var section = Section.Value;
        var tracks = section == SearchSection.Tracks;
        try
        {
            var query = Search.Text.Trim();
            if (debounce) await Task.Delay(350, token);
            IReadOnlyList<LibraryItem> items;
            var emptyMessage = UiText.Get("search.empty");
            if (query.Length == 0)
            {
                emptyMessage = tracks ? UiText.Get("library.likes.empty") : UiText.Get("library.ownPlaylists.empty");
                items = tracks
                    ? (await app.Api.GetLikesAsync(account.Id, token)).Tracks.Take(20).Select(LibraryItem.FromTrack).ToArray()
                    : (await app.Api.GetOwnedPlaylistsAsync(account.Id, token)).Take(20).ToArray();
            }
            else if (ChatMusicLink.IsMusicUrl(query))
            {
                var resolved = await app.Api.ResolveChatMusicAsync(query, token);
                items = [resolved];
                if (tracks && resolved.Playlist != null) emptyMessage = UiText.Get("search.links.openPlaylistTab");
                if (!tracks && resolved.Track != null) emptyMessage = UiText.Get("search.links.openTrackTab");
            }
            else items = (await app.Api.SearchResultsAsync(query, section, token)).Items;
            if (app.Disposed() || generation != Generation || Data.Recipient?.Id != peer) return;
            foreach (var item in items)
            {
                var url = tracks ? item.Track?.PermalinkUrl : item.Playlist is { IsSystemMix: true } mix
                    ? PlaylistSharing.ShareUri(mix)?.AbsoluteUri : item.Playlist?.PermalinkUrl;
                var isPrivate = !tracks && item.Playlist is { IsSystemMix: false, IsPrivate: true, Id: > 0 };
                if (!isPrivate && (url == null || !ChatMusicLink.IsMusicUrl(url))) continue;
                var cover = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
                catalog.Covers.SetCollectionArtwork(cover, item);
                FrameworkElement title = new TextBlock().Text(item.Title).FontSize(14).TextTrimming(TextTrimming.CharacterEllipsis);
                if (isPrivate)
                    title = new DockPanel().LastChildFill().Spacing(6).Left().Children(
                        Icons.View("lock-simple", 14, TextAppearance.MutedIcon).DockRight().CenterVertical(), title);
                var subtitle = new TextBlock().Text(item.Playlist is { } list
                    ? UiText.Format("chats.music.playlistSummary", list.TrackCount, UiText.Plural(list.TrackCount, "collection.track")) : item.Subtitle)
                    .FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
                var button = TrackButtons.Action(new Grid().Columns("44,*").Rows("52").Spacing(12).Children(
                    new Border().CornerRadius(7).ClipToBounds().Child(catalog.Covers.ArtworkLayer(cover)).CenterVertical(),
                    new StackPanel().Vertical().Spacing(3).Column(1).CenterVertical().Children(title, subtitle)),
                    () => app.Run(() => AttachAsync(item, url, subtitle, generation, peer, token)), TrackButtons.Text, 64);
                if (isPrivate) button.Hint(UiText.Get("share.playlist.private"));
                button.CornerRadius = 10; button.Padding = new Thickness(8, 0);
                ((MaterialTrackButton)button).UseListStateLayer();
                ((FrameworkElement)button.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
                Choices.Add(button);
                app.Run(async () =>
                {
                    var image = await catalog.Artwork.GetCollectionArtworkAsync(item);
                    if (app.Disposed() || generation != Generation) return;
                    catalog.Covers.SetCollectionArtwork(cover, item, image, finished: true);
                    Dialog.InvalidateTransitionSnapshot();
                });
            }
            if (Choices.Children.Count == 0)
            {
                Status.Text = emptyMessage;
                EmptyArt.IsVisible = query.Length > 0 && items.Count == 0;
            }
        }
        catch (OperationCanceledException) { }
        catch { if (generation == Generation) Status.Text = UiText.Get("chats.music.loadFailed"); }
        finally
        {
            if (generation == Generation)
            {
                Loading.SetLoading(false);
                Field.Glyph.SetLoading(false);
                Dialog.InvalidateTransitionSnapshot();
            }
        }
    }

    private async Task AttachAsync(LibraryItem item, string? url, TextBlock subtitle, long generation,
        long peer, CancellationToken token)
    {
        bool Current() => !app.Disposed() && !token.IsCancellationRequested && generation == Generation &&
            Data.Recipient?.Id == peer && Dialog.IsOpen && ui.CanAttach();
        if (!Current() || !Choices.IsEnabled) return;
        if (item.Playlist is { } playlist && (playlist.IsSystemMix || playlist.IsPrivate))
        {
            Choices.IsEnabled = false;
            subtitle.Text = playlist.IsSystemMix ? UiText.Get("share.mix.checkingAccess") : UiText.Get("share.link.loadingSecret");
            try
            {
                var resolved = playlist.IsSystemMix ? await app.Api.GetMixForSharingAsync(playlist.Urn, token) : await catalog.Sharing().FetchPlaylistAsync(playlist, token);
                if (!Current()) return;
                url = resolved.IsSystemMix || resolved.IsPrivate ? PlaylistSharing.ShareUri(resolved)?.AbsoluteUri : null;
                if (url == null)
                {
                    subtitle.Text = playlist.IsSystemMix ? UiText.Get("share.mix.publicLinkUnavailable") : UiText.Get("share.link.secretUnavailable");
                    return;
                }
                item = LibraryData.FromPlaylist(resolved);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch
            {
                if (Current()) subtitle.Text = UiText.Get("share.link.getFailed");
                return;
            }
            finally { if (generation == Generation) Choices.IsEnabled = true; }
        }
        if (url == null) return;
        Remember(url, item);
        ClosePicker();
        ui.InsertLink(url);
    }
}
