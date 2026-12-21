using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private static TextBlock DetailSubtitle() => new CommentTextBlock().FontSize(14).FontWeight(FontWeight.Normal)
        .Foreground(Muted).VerticalTextAlignment(TextAlignment.Center).TextTrimming(TextTrimming.CharacterEllipsis);

    private static Grid DetailPageHeading(Button play, TextBlock title, FrameworkElement subtitle) =>
        new Grid().Columns("Auto,*").Rows("Auto").Spacing(18).Children(play.Column(0).CenterVertical(),
            new StackPanel().Vertical().Spacing(3).Column(1).CenterVertical().Children(title, subtitle));

    private FrameworkElement TrackDetailPageView()
    {
        trackDetailCover = new Image().StretchMode(Stretch.UniformToFill);
        trackDetailBackdrop = new Image().StretchMode(Stretch.UniformToFill);
        trackDetailBackdrop.IsHitTestVisible = false;
        trackDetailTitle = new CommentTextBlock().FontSize(28).Bold().Height(36).TextWrapping(TextWrapping.NoWrap).TextTrimming(TextTrimming.CharacterEllipsis);
        trackDetailAuthor = DetailSubtitle();
        AttachUserLink(trackDetailAuthor, () => trackDetailState?.Track.User);
        trackDetailMeta = DetailSubtitle();
        trackDetailHd = Icons.View("high-definition", 24, MutedIcon).Width(28).Height(21).IsVisible(false);
        trackDetailHdGroup = new StackPanel().Horizontal().Spacing(6).Height(21).IsVisible(false).Children(
            new CommentTextBlock().Text("·").FontSize(14).Foreground(Muted).CenterVertical(), trackDetailHd);
        trackDetailMetadataLine = new TrackMetadataLine(trackDetailAuthor, trackDetailMeta, trackDetailHdGroup);
        trackDetailPlayIcon = Icons.View("play-solid", 28, TrackButtons.OnSurface).Center();
        trackDetailPlay = TrackButtons.Icon(trackDetailPlayIcon,
            () => { if (trackDetailState is { } state) SelectLibraryTrack(state.Track); }, TrackButtons.Glass, 64);
        trackDetailWaveform = new TrackWaveform().Height(146);
        trackDetailWaveform.SeekRequested += fraction => { if (trackDetailState is { } state) Run(() => SeekLikedTrackAsync(state.Track, fraction)); };
        trackDetailPosition = new CommentTextBlock().Text("0:00").FontSize(11).Bold().Right();
        trackDetailDuration = new CommentTextBlock().FontSize(11).Right();
        trackDetailMarkerLayer = new CommentMarkerLayer();
        trackDetailMarkerLayer.Columns("*").Rows("*").Top().Height(24).Margin(0, 103, 0, 0);
        trackWaveCommentPreview = new WaveCommentPreview();
        trackCommentPreviewTimer = new DispatcherTimer(TimeSpan.FromSeconds(4));
        trackCommentPreviewTimer.Tick += () => { trackCommentPreviewTimer.Stop(); trackAutoComment = null; RefreshTrackCommentPreview(); };
        trackDetailWaveformLayer = new ViewportGrid().Columns("*").Rows("*").Height(146).Children(trackDetailWaveform, trackDetailMarkerLayer, trackWaveCommentPreview);
        trackDetailWaveformLayer.SizeChanged += _ => PositionTrackCommentMarkers();
        var waveform = new Grid().Columns("*,42").Rows("Auto").Spacing(8).Children(trackDetailWaveformLayer.Column(0),
            new StackPanel().Vertical().Spacing(12).Margin(0, 91, 0, 0).Column(1).Children(trackDetailPosition, trackDetailDuration));
        var titleBlock = DetailPageHeading(trackDetailPlay, trackDetailTitle, trackDetailMetadataLine);
        trackDetailHeart = Icons.View("heart", 18, TrackButtons.OnSurface).CenterVertical();
        trackDetailLikeCount = new TextBlock().FontSize(14).Bold().CenterVertical();
        trackDetailLike = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(trackDetailHeart, trackDetailLikeCount),
            () => { if (trackDetailState is { } state) Run(() => ToggleTrackLikeAsync(state.Track)); }, TrackButtons.Glass, height: 44);
        var comment = TrackCommentComposerView();
        var queue = TrackButtons.Icon(Icons.View("queue", 20).Center(),
            () => { if (trackDetailState is { } state) EnqueueTrack(state.Track, false); }, TrackButtons.Glass, size: 44).Hint(UiText.Get("queue.actions.add"));
        trackDetailRepostIcon = Icons.View("repeat", 20, TrackButtons.OnSurface);
        trackDetailRepostCount = new TextBlock().FontSize(14).Bold().CenterVertical();
        trackDetailRepost = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(trackDetailRepostIcon.CenterVertical(), trackDetailRepostCount),
            () => { if (trackDetailState is { } state) Run(() => ToggleTrackRepostAsync(state.Track)); }, TrackButtons.Glass, height: 44).Hint(UiText.Get("reposts.action.repost"));
        AttachTrackQueueMenu(queue, () => trackDetailState?.Track);
        var playlist = AddToPlaylistButton(() => trackDetailState?.Track, TrackButtons.Glass, 44);
        var actions = trackCommentActions = new TrackCommentActionRow(TrackButtons.Connected(trackDetailLike, trackDetailRepost), comment,
            new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Children(ShareTrackButton(() => trackDetailState?.Track), playlist, queue));
        var coverFrame = ArtworkPreviewButton(trackDetailCover, () => trackDetailState?.Track.Title,
            () => trackDetailState?.Track.ArtworkUrl ?? trackDetailState?.Track.User?.AvatarUrl, out trackCoverMenu, flipCanvas: true).Column(1);
        // Video is already darkened by the player's blur. Apply the scrim only to still artwork.
        FrameworkElement[] background = [trackDetailBackdrop, trackDetailScrim = new Border().Background(ArtworkBackdrop.CardScrim),
            trackCanvasLayer, new ArtworkGlassSheen(deferResize: true)];
        var hero = new Border().ClipToBounds();
        if (OperatingSystem.IsLinux())
        {
            // Keep the large clipped cover and the static action chrome out
            // of the scrolling draw list. Playback still updates the waveform
            // independently, and visual changes invalidate each local cache.
            coverFrame.CacheMode = new BitmapCache();
            actions.CacheMode = new BitmapCache();
            // Only the background reaches the rounded corners. Rasterize the
            // mask with the artwork, keeping the inset player controls live.
            var artwork = new Border().CornerRadius(20).ClipToBounds().Background(Raised)
                .Child(new Grid().Columns("*").Rows("*").Children(background));
            artwork.CacheMode = new BitmapCache();
            background = [artwork];
        }
        else hero.CornerRadius(20).Background(Raised);
        var heroColumns = new TrackPageColumns(
            new ViewportGrid().Columns("*").Rows("Auto,*,44").Children(titleBlock.Row(0), waveform.Row(1).CenterVertical(), actions.Row(2)),
            coverFrame, true, background).Initialize();
        hero.Child(heroColumns);
        trackDetailGlass = AttachCardGlass(heroColumns, trackDetailBackdrop, deferRefraction: true);
        var heroShadow = new CardShadow(hero, opaqueCenter: OperatingSystem.IsLinux()).Margin(-12, -8, -12, -16);
        trackDetailError = new TextBlock().FontSize(12).Foreground(Muted).TextWrapping(TextWrapping.Wrap);
        trackDetailDescription = new DescriptionTextBlock { FontSize = 14, FontWeight = FontWeight.Normal, Foreground = Muted };
        trackDescriptionLinks = new DescriptionLinks(trackDetailDescription, uri => OpenSettingsUrl(uri.AbsoluteUri))
        { LoadIcon = demo ? null : (uri, token) => (descriptionFavicons ??= new(imageDiskCache)).LoadAsync(uri, token) };
        trackDetailLicense = new TextBlock().FontSize(12).Foreground(Muted);
        trackDetailCommentsTitle = new TextBlock().FontSize(21).Bold();
        trackDetailCommentsStatus = new TextBlock().FontSize(13).Foreground(Muted).TextWrapping(TextWrapping.Wrap);
        trackDetailComments = new ViewportStackPanel { Viewport = () => trackDetailScroll.Bounds }.Vertical().Spacing(26);
        trackCommentsLoadingView = new LibraryLoadingView(trackDetailComments, preview: true);
        trackCommentsLoadingView.Skeleton.CommentRows = true;
        trackCommentsLoadingView.Skeleton.PreviewItems = 3;
        trackCommentsLoadingView.Skeleton.SetGeometry(0, 1, false);
        page.Changed += () =>
        {
            trackCommentsLoadingView.Skeleton.SetActive(page.Value == Page.Track && trackCommentsLoadingView.Loading);
            if (page.Value != Page.Track) { ResetTrackCommentPreview(); ClearTrackCanvas(); }
        };
        trackDetailMoreComments = TrackButtons.Action(new TextBlock().Text(UiText.Get("comments.loadMore")).FontSize(14).SemiBold()
            .Foreground(TrackButtons.OnSurface), () => Run(MoreTrackCommentsAsync), TrackButtons.Text).Left();
        var content = new ViewportStackPanel { Viewport = () => trackDetailScroll.Bounds, ArrangeVisibleOnly = false }.Vertical().Spacing(24).Column(0).Children(trackDetailDescription, trackDetailLicense,
            new Border().Height(1).Background(Raised),
            new Grid().Columns("*,Auto").Rows("Auto").Spacing(12).Children(trackDetailCommentsTitle.Column(0).CenterVertical(), TrackCommentSortView().Column(1)),
            trackDetailCommentsStatus, trackCommentsLoadingView.Root, trackDetailMoreComments);
        var body = new TrackPageColumns(content, TrackDetailSidebarView()).Initialize().Margin(0, 8, 0, 0);
        trackDetailOverview = body;
        var sections = TrackDetailSectionsView();
        // Extend the viewport equally for the shadow; the matching inner padding
        // keeps the page aligned with the full content width on both sides.
        return trackDetailScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).Margin(-12, 0, -12, 0)
            .Content(new ViewportStackPanel { Viewport = () => trackDetailScroll.Bounds, ArrangeVisibleOnly = false }.Vertical().Spacing(24).Padding(12, 8, 12, 28)
                .Children(heroShadow, trackDetailError, sections, body, TrackDetailSectionContentView()));
    }

    private Button trackDetailRepost = null!;
    private Image trackDetailRepostIcon = null!;
    private TextBlock trackDetailRepostCount = null!;
}
