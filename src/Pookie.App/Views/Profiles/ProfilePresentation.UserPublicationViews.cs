using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal sealed class UserPublicationView
    {
        internal LibraryItem? Item;
        internal long Revision;
        internal LikedTrackRow? Track;
        internal UserPublicationByline? TrackByline, PlaylistByline;
        internal FrameworkElement? Playlist;
        internal Image Cover = null!, Play = null!;
        internal TextBlock Author = null!, Title = null!, Count = null!;
        internal readonly List<CompactTrackRow> Preview = [];
        internal readonly List<UserPlaylistActionView> Actions = [];
    }

    internal ItemsControl UserPublicationList { get; private set; } = null!;

    internal ViewportItemsHost UserPublicationHost { get; private set; } = null!;
    private TextBlock userActivityEmpty = null!;
    internal readonly Dictionary<StackPanel, UserPublicationView> UserPublicationViews = [];

    private FrameworkElement UserPublicationListView()
    {
        UserPublicationList = new ItemsControl { PookieEstimatedRowHeight = TrackRowLayout.Stride }.Items(Array.Empty<LibraryItem>(), item => item.Key)
            .ItemsLayout(new RowsLayout()).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0, 0, 0, 36));
        UserPublicationList.ItemTemplate = new DelegateTemplate<LibraryItem>(context =>
        {
            var host = new StackPanel().Vertical();
            UserPublicationViews.Add(host, new()); context.Register("host", host); return host;
        }, (_, item, _, context) => BindUserPublication(context.Get<StackPanel>("host"), item),
            (_, _, _, context) => ClearUserPublication(context.Get<StackPanel>("host")));
        return UserPublicationHost = new ViewportItemsHost(UserPublicationList, () => UserOverviewScroll.Bounds, Ui.ScrollShellWheel,
            delta => UserOverviewScroll.SetScrollOffsets(0, UserOverviewScroll.VerticalOffset + delta), trailingGap: 36).Initialize();
    }

    private UserPublicationByline PooledUserByline(TextBlock author)
    {
        var actor = new TextBlock().FontSize(12).Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis);
        AttachUserLink(actor, () => ProfileState?.User);
        return new(author, actor, new TextBlock().FontSize(11).Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis), false);
    }

    private void BindUserPublication(StackPanel host, LibraryItem item)
    {
        ClearUserPublication(host);
        var view = UserPublicationViews[host]; view.Item = item;
        var revision = ++view.Revision; var user = ProfileState!.User; var generation = Ui.Navigation.NavigationGeneration;
        bool Current() => view.Item != null && view.Revision == revision && IsUserProfileCurrent(user.Id, generation);
        var repost = item.ActivityType?.Contains("repost", StringComparison.OrdinalIgnoreCase) == true;
        var date = PlaylistMetadata.PublicationDate(item.ActivityAt ?? item.Track?.CreatedAt ?? item.Playlist?.CreatedAt);
        FrameworkElement body;
        if (item.Track is { } track)
        {
            view.Track ??= CreateUserTrackRow(publication: true, pooled: true,
                byline: author => view.TrackByline = PooledUserByline(author));
            view.TrackByline!.Bind(user.Username, date, repost);
            UserPublicationRows.Add(view.Track);
            Ui.Rows.BindLibraryTrackRow(view.Track, track); body = view.Track.Root;
        }
        else
        {
            view.Playlist ??= CreatePooledUserPlaylist(view);
            BindPooledUserPlaylist(view, Current);
            view.PlaylistByline!.Bind(user.Username, date, repost); body = view.Playlist;
        }
        if (host.Children.Count > 0 && !ReferenceEquals(host.Children[0], body)) host.Remove(host.Children[0]);
        if (host.Children.Count == 0) host.Add(body);
        UserPublications.Add((item, body));
    }

    private FrameworkElement CreatePooledUserPlaylist(UserPublicationView view)
    {
        void Open() { if (view.Item is { } item) Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item)); }
        view.Cover = new Image().Width(TrackRowLayout.CoverSize).Height(TrackRowLayout.CoverSize).StretchMode(Stretch.UniformToFill);
        view.Title = new TextBlock().FontSize(15).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        view.Title.Cursor = CursorType.Hand;
        view.Title.MouseDown += args => { if (args.Button == MouseButton.Left) { args.Handled = true; Open(); } };
        view.Author = new TextBlock().FontSize(12).SemiBold().Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis);
        AttachUserLink(view.Author, () => view.Item?.Playlist?.User);
        view.Play = Icons.View("play-solid", 20, TrackButtons.OnSurface).Center();
        var play = TrackButtons.Icon(view.Play, () => { if (view.Item is { } item) Ui.Runtime.Run(() => Ui.Library.PlayLibraryCollectionAsync(item)); }, TrackButtons.Glass, TrackRowLayout.ActionSize);
        view.PlaylistByline = PooledUserByline(view.Author);
        var heading = new Grid().Columns("36,*").Rows("36").Spacing(10).Children(play.Column(0),
            new StackPanel().Vertical().Spacing(3).CenterVertical().Column(1).Children(view.PlaylistByline, view.Title));
        var artwork = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .Content(new Border().CornerRadius(TrackRowLayout.CornerRadius).ClipToBounds().Child(Ui.Artwork.Covers.ArtworkLayer(view.Cover))).OnClick(Open);
        var preview = new StackPanel().Vertical().Spacing(2);
        for (var i = 0; i < 3; i++)
        {
            var row = Ui.Rows.CreateCompactTrackRow(track => { if (view.Item is { } item) Ui.Runtime.Run(() => PlayUserPlaylistTrackAsync(item, track)); }, dense: true);
            row.Root.Margin = new Thickness(-8, 0, -8, 0); row.Root.IsVisible = false;
            view.Preview.Add(row); preview.Add(row.Root);
        }
        view.Count = new TextBlock().FontSize(12).SemiBold();
        var more = TrackButtons.Action(view.Count, Open, TrackButtons.Text, 28).Padding(8, 0).Margin(-8, 0).Left();
        var actions = UserPlaylistActions(view.Item!, view.Actions, currentItem: () => view.Item);
        var root = new Grid().Columns($"{TrackRowLayout.CoverSize},*").Rows("Auto").Spacing(TrackRowLayout.ColumnGap).Children(artwork.Column(0).Margin(0, 8, 0, 0).Top(),
            new StackPanel().Vertical().Spacing(10).Margin(TrackRowLayout.ContentInset, 8, TrackRowLayout.ContentInset, 0).Column(1)
                .Children(heading, preview, more, actions));
        VisualTree.Visit(root, element =>
        {
            if (element is MaterialTrackButton button)
            {
                if (button.StyleName == TrackButtons.Glass) button.UseCardGlassFallback();
                button.RetainDecorationOnDetach = true;
            }
        });
        if (OperatingSystem.IsLinux()) root.CacheMode = new BitmapCache();
        return root;
    }

    private void BindPooledUserPlaylist(UserPublicationView view, Func<bool> current)
    {
        var item = view.Item!; var playlist = item.Playlist!;
        view.Title.Text = item.Title; view.Author.Text = playlist.User?.Username ?? item.Subtitle;
        view.Play.Source = Icons.Source(Ui.Queue.State.Context?.Key == item.Key && Ui.PlaybackState.IsPlaying.Value ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
        userPlaylistPlayIcons.Add((item, view.Play)); UserPublicationCovers.Add(view.Cover);
        foreach (var actions in view.Actions) { actions.Item = item; UserPlaylistActionViews.Add(actions); }
        RefreshUserPlaylistActions(); Ui.Artwork.Covers.SetCollectionArtwork(view.Cover, item);
        var count = PlaylistMetadata.TrackCount(playlist);
        view.Count.Text = UiText.Compose($"{(count == 1 ? UiText.Get("common.total") : UiText.Get("common.all"))} {count:N0} {UiText.Plural(count, "collection.track")}");
        void Preview(SoundCloudTrack[] tracks)
        {
            var values = tracks.Where(track => !string.IsNullOrWhiteSpace(track.Title)).Take(3).ToArray();
            for (var i = 0; i < view.Preview.Count; i++)
            {
                var row = view.Preview[i]; Ui.Rows.BindCompactTrackRow(row, i < values.Length ? values[i] : null);
                row.Root.IsVisible = row.Track != null;
                if (row.Track != null && !UserPreviewRows.Contains(row)) UserPreviewRows.Add(row);
            }
        }
        Preview(Ui.LibraryView.State.Details.GetValueOrDefault(item.Key)?.Tracks.Tracks ?? playlist.Tracks ?? []);
        Ui.Runtime.Run(async () =>
        {
            try
            {
                var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
                if (!current()) return;
                Ui.Artwork.Covers.SetCollectionArtwork(view.Cover, item, source, finished: true);
                if (view.Preview.Any(row => row.Track != null) || playlist.TrackCount == 0) return;
                var detail = Ui.LibraryView.State.Details.GetValueOrDefault(item.Key) ?? await Ui.Runtime.Api.GetCollectionDetailAsync(item, Ui.Runtime.Lifetime.Token);
                if (!current()) return;
                Ui.LibraryView.State.Details[item.Key] = detail; Preview(detail.Tracks.Tracks);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException) { }
        });
    }

    private void ClearUserPublication(StackPanel host)
    {
        if (!UserPublicationViews.TryGetValue(host, out var view)) return;
        if (view.Item == null) { host.Clear(); return; }
        UserPublications.RemoveAll(entry => ReferenceEquals(entry.Root, view.Track?.Root) || ReferenceEquals(entry.Root, view.Playlist));
        view.Item = null; ++view.Revision;
        if (view.Track is { } track) { Ui.Rows.ClearLibraryTrackRow(track); UserPublicationRows.Remove(track); }
        foreach (var row in view.Preview) { Ui.Rows.BindCompactTrackRow(row, null); UserPreviewRows.Remove(row); }
        if (view.Playlist != null)
        {
            Ui.Artwork.Covers.ClearCardArtwork(view.Cover); UserPublicationCovers.Remove(view.Cover);
            userPlaylistPlayIcons.RemoveAll(entry => ReferenceEquals(entry.Icon, view.Play));
        }
        foreach (var actions in view.Actions) UserPlaylistActionViews.Remove(actions);
    }

    internal void DisposeUserPublicationViews()
    {
        foreach (var (host, view) in UserPublicationViews)
        {
            ClearUserPublication(host);
            if (view.Track is { } track) { track.ReleaseRenderingResources(); Ui.RowState.LikedRows.Remove(track.Root); }
            foreach (var row in view.Preview) Ui.RowState.CompactTrackRows.Remove(row);
            if (view.Playlist != null) VisualTree.Visit(view.Playlist, element =>
            { if (element is MaterialTrackButton button) button.ReleaseDecorationResources(); });
        }
        UserPublicationViews.Clear();
    }
}
