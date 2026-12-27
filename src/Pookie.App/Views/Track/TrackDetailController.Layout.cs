using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    internal static TextBlock DetailSubtitle() => new CommentTextBlock().FontSize(14).FontWeight(FontWeight.Normal)
        .Foreground(TextAppearance.Secondary).VerticalTextAlignment(TextAlignment.Center).TextTrimming(TextTrimming.CharacterEllipsis);

    internal static Grid DetailPageHeading(Button play, FrameworkElement title, FrameworkElement subtitle) =>
        new Grid().Columns("Auto,*").Rows("Auto").Spacing(18).Children(play.Column(0).CenterVertical(),
            new StackPanel().Vertical().Spacing(3).Column(1).CenterVertical().Children(title, subtitle));

    internal FrameworkElement Build()
    {
        Cover = new Image().StretchMode(Stretch.UniformToFill);
        Backdrop = new Image().StretchMode(Stretch.UniformToFill);
        Backdrop.IsHitTestVisible = false;
        TitleLabel = new CommentTextBlock().FontSize(28).Bold().Height(36).TextWrapping(TextWrapping.NoWrap).TextTrimming(TextTrimming.CharacterEllipsis);
        Author = DetailSubtitle();
        views.UserLink(Author, () => State?.Track.User);
        Meta = DetailSubtitle();
        Hd = Icons.View("high-definition", 24, TextAppearance.MutedIcon).Width(28).Height(21).IsVisible(false);
        HdGroup = new StackPanel().Horizontal().Spacing(6).Height(21).IsVisible(false).Children(
            new CommentTextBlock().Text("·").FontSize(14).Foreground(TextAppearance.Secondary).CenterVertical(), Hd);
        MetadataLine = new TrackMetadataLine(Author, Meta, HdGroup);
        PlayIcon = Icons.View("play-solid", 28, TrackButtons.OnSurface).Center();
        PlayButton = TrackButtons.Icon(PlayIcon,
            () => { if (State is { } state) audio.Select(state.Track); }, TrackButtons.Glass, 64);
        ((MaterialTrackButton)PlayButton).UseLightGlassFinish();
        Waveform = new TrackWaveform().Height(146);
        Waveform.SeekRequested += fraction => { if (State is { } state) app.Run(() => audio.SeekAsync(state.Track, fraction)); };
        PositionLabel = new CommentTextBlock().Text("0:00").FontSize(11).Bold().Right();
        DurationLabel = new CommentTextBlock().FontSize(11).Right();
        var waveformLayer = Comments.BuildWaveformLayer(Waveform);
        var waveform = new Grid().Columns("*,42").Rows("Auto").Spacing(8).Children(waveformLayer.Column(0),
            new StackPanel().Vertical().Spacing(12).Margin(0, 91, 0, 0).Column(1).Children(PositionLabel, DurationLabel));
        var titleBlock = DetailPageHeading(PlayButton, Icons.WithGoPlus(goPlusBadge, TitleLabel), MetadataLine);
        Heart = Icons.View("heart", 18, TrackButtons.OnSurface).CenterVertical();
        LikeCount = new TextBlock().FontSize(14).Bold().CenterVertical();
        LikeButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(Heart, LikeCount),
            () => { if (State is { } state) app.Run(() => social.ToggleLike(state.Track)); }, TrackButtons.Glass, height: 44);
        var queue = TrackButtons.Icon(Icons.View("queue", 20).Center(),
            () => { if (State is { } state) audio.Enqueue(state.Track, false); }, TrackButtons.Glass, size: 44).Hint(UiText.Get("queue.actions.add"));
        RepostIcon = Icons.View("repeat", 20, TrackButtons.OnSurface);
        RepostCount = new TextBlock().FontSize(14).Bold().CenterVertical();
        RepostButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(8).Children(RepostIcon.CenterVertical(), RepostCount),
            () => { if (State is { } state) app.Run(() => social.ToggleRepost(state.Track)); }, TrackButtons.Glass, height: 44).Hint(UiText.Get("reposts.action.repost"));
        views.Menu.Attach(queue, () => State?.Track);
        var playlist = views.Playlist(() => State?.Track, TrackButtons.Glass, 44);
        var actions = Comments.BuildActions(TrackButtons.Connected(LikeButton, RepostButton),
            new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Children(views.Sharing.TrackButton(() => State?.Track), playlist, queue));
        var coverFrame = views.Preview(Cover, () => State?.Track.Title,
            () => State?.Track.ArtworkUrl ?? State?.Track.User?.AvatarUrl).Column(1);
        // Video is already darkened by the player's blur. Apply the scrim only to still artwork.
        FrameworkElement[] background = [Backdrop, Scrim = new Border().Background(ArtworkBackdrop.CardScrim),
            audio.Canvas, new ArtworkGlassSheen()];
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
            var artwork = new Border().CornerRadius(20).ClipToBounds().Background(PopupAppearance.Raised)
                .Child(new Grid().Columns("*").Rows("*").Children(background));
            artwork.CacheMode = new BitmapCache();
            background = [artwork];
        }
        else hero.CornerRadius(20).Background(PopupAppearance.Raised);
        var heroColumns = new TrackPageColumns(
            new ViewportGrid().Columns("*").Rows("Auto,*,44").Children(titleBlock.Row(0), waveform.Row(1).CenterVertical(), actions.Row(2)),
            coverFrame, true, background).Initialize();
        hero.Child(heroColumns);
        Glass = views.Glass(heroColumns, Backdrop);
        var heroShadow = new CardShadow(hero, opaqueCenter: OperatingSystem.IsLinux()).Margin(-12, -8, -12, -16);
        trackDetailError = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap);
        DescriptionText = new DescriptionTextBlock { FontSize = 14, FontWeight = FontWeight.Normal, Foreground = TextAppearance.Secondary };
        DescriptionLinks = new DescriptionLinks(DescriptionText, uri => shell.OpenUrl(uri.AbsoluteUri))
        { LoadIcon = app.Demo ? null : views.Icon };
        trackDetailLicense = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary);
        var commentHeader = Comments.BuildHeader();
        app.Page.Changed += OnPageChanged;
        var content = new ViewportStackPanel { Viewport = () => Scroll.Bounds, ArrangeVisibleOnly = false }.Vertical().Spacing(24).Column(0).Children(DescriptionText, trackDetailLicense,
            new Border().Height(1).Background(PopupAppearance.Raised),
            commentHeader, Comments.Status, Comments.Loading.Root, Comments.More);
        var body = new TrackPageColumns(content, TrackDetailSidebarView()).Initialize().Margin(0, 8, 0, 0);
        Overview = body;
        var sections = TrackDetailSectionsView();
        // Extend the viewport equally for the shadow; the matching inner padding
        // keeps the page aligned with the full content width on both sides.
        return Scroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).Margin(-12, 0, -12, 0)
            .Content(new ViewportStackPanel { Viewport = () => Scroll.Bounds, ArrangeVisibleOnly = false }.Vertical().Spacing(24).Padding(12, 8, 12, 28)
                .Children(heroShadow, trackDetailError, sections, body, TrackDetailSectionContentView()));
    }

    private void OnPageChanged()
    {
        Comments.RefreshVisibility();
        if (app.Page.Value != Page.Track) audio.ClearCanvas();
    }

    internal Button RepostButton = null!;
    internal Image RepostIcon = null!;
    internal TextBlock RepostCount = null!;
}
