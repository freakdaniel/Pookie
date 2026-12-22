using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    internal TextBlock trackDetailSidebarLikes = null!, SidebarReposts = null!;
    internal StackPanel Fans = null!, Albums = null!;
    internal TrackCollectionGrid Playlists = null!;
    private FrameworkElement trackDetailFansSection = null!, trackDetailPlaylistsSection = null!, trackDetailAlbumsSection = null!;
    private TrackSidebar? renderedTrackSidebar;
    private long renderedSidebarTrack, renderedSidebarGeneration;

    private FrameworkElement TrackDetailSidebarView()
    {
        trackDetailAvatar = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.Width(64).Height(64).StretchMode(Stretch.UniformToFill);
        trackDetailAuthorName = new TextBlock().FontSize(16).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        trackDetailAuthorStats = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        var profile = TrackButtons.Action(new Grid().Columns("64,*").Rows("Auto").Spacing(14).Children(
            new Border().CornerRadius(32).ClipToBounds().Child(trackDetailAvatar).Column(0),
            new StackPanel().Vertical().Spacing(6).CenterVertical().Column(1).Children(trackDetailAuthorName, trackDetailAuthorStats)),
            () => { if (State?.Track.User is { Id: > 0 } user) app.Run(() => views.OpenItem(new("user:" + user.Id, user.Username, UiText.Get("common.artist"), user.AvatarUrl, User: user))); },
            TrackButtons.Text, 72).Padding(0);
        ((FrameworkElement)profile.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        trackDetailStats = new TextBlock(); trackDetailSidebarLikes = new TextBlock(); SidebarReposts = new TextBlock();
        FrameworkElement Metric(TextBlock value, string label)
        {
            value.FontSize(17).Bold().TextTrimming(TextTrimming.CharacterEllipsis);
            return new Border().Background(PopupAppearance.Raised).CornerRadius(12).Padding(10, 14).Child(
                new StackPanel().Vertical().Spacing(5).Children(value, new TextBlock().Text(label).FontSize(10).Foreground(TextAppearance.Secondary)));
        }
        var stats = new Grid().Columns("1.4*,*,*").Rows("Auto").Spacing(8).Children(
            Metric(trackDetailStats, UiText.Get("track.stats.plays")).Column(0), Metric(trackDetailSidebarLikes, UiText.Get("library.likes")).Column(1),
            Metric(SidebarReposts, UiText.Get("profile.reposts.title")).Column(2));
        Fans = new StackPanel().Vertical().Spacing(8);
        Playlists = new TrackCollectionGrid(2, 0, 16);
        Albums = new StackPanel().Vertical().Spacing(4);
        trackDetailFansSection = SidebarSection(UiText.Get("profile.fans"), Fans);
        trackDetailPlaylistsSection = SidebarSection(UiText.Get("track.sections.playlists"), Playlists, TrackSection.Playlists);
        trackDetailAlbumsSection = SidebarSection(UiText.Get("track.sections.albums"), Albums, TrackSection.Albums);
        trackDetailRelatedStatus = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        var related = new StackPanel().Vertical().Spacing(4);
        for (var i = 0; i < 6; i++)
        {
            var row = views.Compact(); row.Root.Margin = new Thickness(-8, 0, -8, 0);
            if (OperatingSystem.IsLinux()) row.Root.CacheMode = new BitmapCache();
            RelatedRows.Add(row); related.Add(row.Root);
        }
        var artistRow = new Grid().Columns("*,40").Rows("Auto").Spacing(12).Children(profile.Column(0),
            views.Follow(() => State?.Track.User).Column(1).CenterVertical());
        return new ViewportStackPanel { Viewport = () => Scroll.Bounds, ArrangeVisibleOnly = false }.Vertical().Spacing(28).Children(artistRow, stats, trackDetailFansSection,
            new StackPanel().Vertical().Spacing(14).Children(SidebarHeading(UiText.Get("track.related.heading"), TrackSection.Related), trackDetailRelatedStatus, related),
            trackDetailPlaylistsSection, trackDetailAlbumsSection);
    }

    private FrameworkElement SidebarHeading(string title, TrackSection section) =>
        views.Header(title, () => app.Run(() => OpenTrackSectionAsync(section)));

    private FrameworkElement SidebarSection(string title, FrameworkElement rows, TrackSection? section = null) => new StackPanel().Vertical().Spacing(14)
        .Children(section is { } target ? SidebarHeading(title, target) : new TextBlock().Text(title).FontSize(18).Bold(), rows);

    private async Task LoadTrackDetailSidebarAsync(long id, long generation, CancellationToken token)
    {
        try
        {
            var result = await app.Api.GetTrackSidebarAsync(id, token);
            await WaitForTrackResizePaintAsync(token);
            if (!IsCurrent(id, generation)) return;
            State = State! with { Sidebar = result, SidebarLoading = false };
            RenderTrackDetailSidebar();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            if (!IsCurrent(id, generation)) return;
            State = State! with { SidebarLoading = false };
            RenderTrackDetailSidebar();
        }
    }

    private void RenderTrackDetailSidebar()
    {
        if (State is not { } state) return;
        var data = state.Sidebar;
        trackDetailFansSection.IsVisible = data is { Fans.Length: > 0 };
        trackDetailPlaylistsSection.IsVisible = data is { Playlists.Length: > 0 };
        trackDetailAlbumsSection.IsVisible = data is { Albums.Length: > 0 };
        if (renderedSidebarTrack == state.Track.Id && renderedSidebarGeneration == app.Navigation.Generation && ReferenceEquals(renderedTrackSidebar, data)) return;
        renderedSidebarTrack = state.Track.Id; renderedSidebarGeneration = app.Navigation.Generation; renderedTrackSidebar = data;
        Fans.Clear(); Playlists.Clear(); Albums.Clear();
        if (data == null) return;
        foreach (var fan in data.Fans)
        {
            var avatar = new Image { VectorCacheMode = ImageVectorCacheMode.Direct }.Width(36).Height(36).StretchMode(Stretch.UniformToFill);
            avatar.Source = Icons.Source("user", TextAppearance.MutedIcon);
            var row = TrackButtons.Action(new Grid().Columns("36,*,Auto").Rows("Auto").Spacing(10).Children(
                new Border().CornerRadius(18).ClipToBounds().Child(avatar).Column(0),
                new TextBlock().Text(fan.User.Username).FontSize(13).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis).Column(1).CenterVertical(),
                new TextBlock().Text(UiText.Compose($"{TrackText.DetailCount(fan.Plays)}{UiText.Get("track.stats.playsSuffix")}")).FontSize(11).Foreground(TextAppearance.Secondary).Column(2).CenterVertical()),
                () => app.Run(() => views.OpenItem(new("user:" + fan.User.Id, fan.User.Username, UiText.Get("common.artist"), fan.User.AvatarUrl, User: fan.User))),
                TrackButtons.Text, 44).Padding(0, 0, 16, 0);
            ((FrameworkElement)row.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
            Fans.Add(row); LoadTrackDetailAvatar(avatar, fan.User.AvatarUrl, state.Track.Id);
        }
        foreach (var item in data.Playlists.Take(4)) Playlists.Add(TrackCollectionCard(item, state.Track.Id));
        foreach (var item in data.Albums) Albums.Add(TrackSidebarCollection(item, state.Track.Id));
    }

    private FrameworkElement TrackCollectionCard(LibraryItem item, long trackId)
    {
        var card = views.Card();
        card.Item = item;
        card.SetArtist(item.User != null);
        card.Title.Text = item.Title; card.Author.Text = item.Subtitle;
        card.Playback.IsVisible = item.Playlist != null;
        views.RefreshCard(card);
        var image = card.Cover;
        var button = card.Root.OnClick(() => app.Run(() => views.OpenItem(item)));
        app.Covers.SetCollectionArtwork(image, item);
        var generation = app.Navigation.Generation;
        app.Run(async () =>
        {
            var source = await app.Artwork.GetCollectionArtworkAsync(item);
            if (IsCurrent(trackId, generation)) app.Covers.SetCollectionArtwork(image, item, source, finished: true);
        });
        return button;
    }

    private FrameworkElement TrackSidebarCollection(LibraryItem item, long trackId)
    {
        var image = new Image().Width(52).Height(52).StretchMode(Stretch.UniformToFill);
        var cover = new Border().CornerRadius(6).ClipToBounds().Child(app.Covers.ArtworkLayer(image));
        app.Covers.SetCollectionArtwork(image, item);
        var row = TrackButtons.Action(new Grid().Columns("52,*").Rows("Auto").Spacing(12).Children(cover.Column(0),
            new StackPanel().Vertical().Spacing(5).CenterVertical().Column(1).Children(
                new TextBlock().Text(item.Title).FontSize(13).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis),
                new TextBlock().Text(item.Subtitle).FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis))),
            () => app.Run(() => views.OpenItem(item)), TrackButtons.Text, 64).Padding(0);
        ((FrameworkElement)row.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        var generation = app.Navigation.Generation;
        app.Run(async () =>
        {
            var source = await app.Artwork.GetCollectionArtworkAsync(item);
            if (IsCurrent(trackId, generation)) app.Covers.SetCollectionArtwork(image, item, source, finished: true);
        });
        return row;
    }
}
