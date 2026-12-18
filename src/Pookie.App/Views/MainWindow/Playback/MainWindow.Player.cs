using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private const double PlayerBarHeight = 72;
    private const int PlayerControlsWidth = 380;
    private const double PlayerIdleIconOpacity = .60;
    private StackPanel playerTrackInfo = null!;
    private TextBlock playerTrackTitle = null!, playerTrackArtist = null!;
    private Grid playerTimeline = null!;
    private static readonly Color LikedHeart = Color.FromRgb(184, 51, 78);
    private static readonly Color PlayerSecondaryText = TextAppearance.Secondary;

    private readonly List<HoverReveal> hoverReveals = [];
    private TextBlock positionLabel = null!, durationLabel = null!;
    private Slider volumeSlider = null!;
    private Button playerRepostButton = null!;

    private readonly LoadingTrack loadingTrack = new();
    private readonly BufferedTrack bufferedTrack = new();
    private readonly PlayerBackdrop playerBackdrop = new();
    private readonly TransitionContentControl miniArtworkFade = new() { IsHitTestVisible = false };
    private readonly Image outgoingMiniArtwork = new Image().StretchMode(Stretch.UniformToFill);
    private Border outgoingMiniCover = null!;
    private (IImageSource Source, long Generation)? queuedMiniArtwork;
    private Border playerArtworkOverlay = null!;
    private Button playerArtworkButton = null!;
    private Button playerPlayButton = null!;
    private DispatcherTimer? hiddenPlayerWarmup;
    private bool expandedLayoutPrepared;

    private void ScheduleHiddenPlayerWarmup()
    {
        if (disposed || playerVisible.Value && expandedLayoutPrepared) return;
        if (hiddenPlayerWarmup == null)
        {
            hiddenPlayerWarmup = new(TimeSpan.FromMilliseconds(150));
            hiddenPlayerWarmup.Tick += PrepareHiddenPlayerBackdrop;
        }
        hiddenPlayerWarmup.Stop();
        hiddenPlayerWarmup.Start();
    }

    private void PrepareHiddenPlayerBackdrop()
    {
        hiddenPlayerWarmup?.Stop();
        if (disposed || Window.ClientSize.Width <= 0 || Window.ClientSize.Height < PlayerBarHeight) return;
        if (!expandedLayoutPrepared && !expandedHost.IsVisible)
        {
            expandedLayoutPrepared = true;
            // Prepare the same two slots as the expanded viewport. No player
            // visibility, playback state or animation clock changes here.
            var viewportWidth = Window.ClientSize.Width;
            var height = Math.Max(0, Window.ClientSize.Height - ExpandedHeaderHeight);
            expandedHeader.Measure(new Size(viewportWidth, ExpandedHeaderHeight));
            expandedHeader.Arrange(new Rect(0, 0, viewportWidth, ExpandedHeaderHeight));
            expandedLayout.Measure(new Size(viewportWidth, height));
            expandedLayout.Arrange(new Rect(0, ExpandedHeaderHeight, viewportWidth, height));

            // Rasterize the two immutable SVGs at their arranged sizes before
            // the first frame that switches to direct presentation. Skip the
            // glass itself: the background here is not the live player.
            using var header = new DialogSnapshot(Window.GraphicsFactory, expandedHeader.Bounds, Display.RenderScale);
            header.Capture(context => VisualTree.Visit(expandedHeader, child =>
            {
                if (child is Image icon) icon.Render(context);
            }), Color.Transparent);
        }
        if (playerVisible.Value) return;
        var display = Display;
        var viewport = display.ClientDip;
        var scale = display.RenderScale;
        var graphics = Window.GraphicsFactory;
        if (!playerBackdrop.PrepareRaster(graphics, display.RenderWidth)) return;

        // Warm the player gradient's image brush and transport glyphs in a
        // temporary surface. The first Play can then paint its own live layer.
        var bounds = new Rect(0, viewport.Height - PlayerBarHeight, viewport.Width, PlayerBarHeight);
        var width = Math.Min(1440, bounds.Width);
        playerContentFrame.Measure(new Size(width, bounds.Height));
        playerContentFrame.Arrange(new Rect((bounds.Width - width) / 2, bounds.Y, width, bounds.Height));
        using var snapshot = new DialogSnapshot(graphics, bounds, scale);
        snapshot.Capture(context =>
        {
            playerBackdrop.RenderRegion(context, bounds, bounds, 1);
            playerContentFrame.Render(context);
        }, Color.Transparent);
    }

    private void ShowCompactPlayerBar()
    {
        if (playerVisible.Value) return;
        if (!OperatingSystem.IsLinux() || !libraryHoverSuspended || !TrackScrollInMotion())
        {
            playerVisible.Value = true;
            return;
        }

        // Reserve the new viewport height once if playback opens during a
        // scroll. Resizing the entire scrolling page on every reveal frame
        // competes with already-delivered wheel input.
        var chrome = playerChrome.Transitions;
        var backdrop = playerBackdrop.Transitions;
        playerChrome.Transitions = playerBackdrop.Transitions = null;
        try { playerVisible.Value = true; }
        finally { playerChrome.Transitions = chrome; playerBackdrop.Transitions = backdrop; }
    }

    private FrameworkElement PlayerBar()
    {
        playbackLoading.Changed += RefreshPlayerTimeline;
        loadingTrack.Height(12);
        bufferedTrack.Height(12);
        progressAnimation.TickCallback = AdvancePlaybackProgress;
        progress.Background = Color.Transparent;
        progress.Padding = new Thickness(0);
        RefreshPlayerTimeline();
        var idleHeart = Icons.View("heart", 19, Color.White);
        var likedHeart = Icons.View("heart-filled", 19, LikedHeart);
        var hoverHeart = Icons.View("heart-filled", 19, Color.FromRgb(255, 255, 255));
        likedHeart.Opacity = 0;
        hoverHeart.Opacity = 0;
        foreach (var heart in new[] { idleHeart, likedHeart, hoverHeart })
            heart.Transitions = [Transition.Create(UIElement.OpacityProperty, 190, Easing.CubicBezier(0.2, 0, 0, 1))];
        bool heartHovered = false;
        void RefreshHeart()
        {
            idleHeart.Opacity = !heartHovered && !isLiked.Value ? PlayerIdleIconOpacity : 0;
            likedHeart.Opacity = isLiked.Value ? 1 : 0;
            hoverHeart.Opacity = heartHovered && !isLiked.Value ? 1 : 0;
        }
        isLiked.Changed += RefreshHeart;
        var heartButton = new Button().Background(Color.Transparent).BorderBrush(Color.Transparent).BorderThickness(0)
            .Padding(0).Width(30).Height(30).CornerRadius(15).Content(new Grid().Columns("*").Rows("*").Children(
                idleHeart.CenterHorizontal().CenterVertical(),
                likedHeart.CenterHorizontal().CenterVertical(),
                hoverHeart.CenterHorizontal().CenterVertical()))
            .BindIsEnabled(likeAvailable)
            .OnMouseEnter(_ => { heartHovered = true; RefreshHeart(); })
            .OnMouseLeave(_ => { heartHovered = false; RefreshHeart(); })
            .OnClick(() => Run(ToggleLikeAsync));
        RefreshHeart();
        ShortcutHint(heartButton, ShortcutAction.Like);
        playerRepostButton = PlayerButton(PlayerRepostGlyph(19, Color.White),
            () => Run(ToggleCurrentTrackRepostAsync), isReposted).BindIsEnabled(repostAvailable);
        void RefreshRepostHint() => playerRepostButton.Hint(isReposted.Value ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
        isReposted.Changed += RefreshRepostHint;
        RefreshRepostHint();
        var share = playerShareButton = PlayerButton(Icons.View("arrow-square-out", 19, Color.White),
            () => { if (current is { } track) OpenShare(Pookie.SoundCloud.LibraryItem.FromTrack(track)); }).BindIsEnabled(playerVisible).Hint(UiText.Get("common.share"));

        outgoingMiniCover = new Border().Child(outgoingMiniArtwork);
        miniArtworkFade.TransitionCompleted += () =>
        {
            outgoingMiniArtwork.Source = null;
            if (queuedMiniArtwork is { } next && next.Generation == playGeneration && !disposed)
                SetMiniArtwork(next.Source, next.Generation);
            else queuedMiniArtwork = null;
        };
        playerArtworkOverlay = new Border().Background(Color.FromArgb(140, 0, 0, 0))
            .Child(Icons.View("arrows-out", 23, Color.White).Center());
        playerArtworkOverlay.Opacity = 0;
        playerArtworkOverlay.Transitions = [Transition.Create(UIElement.OpacityProperty, 180, Easing.CubicBezier(.2, 0, 0, 1))];
        playerArtworkButton = new Button().Background(Color.FromRgb(59, 59, 59)).BorderThickness(0).Padding(0)
            .CornerRadius(6).Width(48).Height(48)
            .Content(new Border().CornerRadius(6).ClipToBounds()
                .Child(new Grid().Columns("*").Rows("*").Children(artwork, miniArtworkFade, playerArtworkOverlay)))
            .Hint(UiText.Get("player.expand"))
            .OnMouseEnter(_ => playerArtworkOverlay.Opacity = 1)
            .OnMouseLeave(_ => playerArtworkOverlay.Opacity = 0)
            .OnGotFocus(() => playerArtworkOverlay.Opacity = KeyboardFocusFeedback.IsVisible(playerArtworkButton) || playerArtworkButton.IsMouseOver ? 1 : 0)
            .OnLostFocus(() => playerArtworkOverlay.Opacity = 0)
            .OnClick(() => SetExpandedPlayer(true));

        playerTrackTitle = new CommentTextBlock().BindText(title).FontSize(13).Bold().Foreground(TrackButtons.OnSurface)
            .Height(18).TextTrimming(TextTrimming.CharacterEllipsis);
        playerTrackArtist = new CommentTextBlock().BindText(artist).FontSize(11).Foreground(PlayerSecondaryText)
            .Height(16).TextTrimming(TextTrimming.CharacterEllipsis);
        AttachTrackTitle(playerTrackTitle, () => current);
        AttachUserLink(playerTrackArtist, () => current?.User);
        playerTrackInfo = new StackPanel().Vertical().Spacing(4).MaxWidth(180).Margin(4, 0, 0, 0).CenterVertical()
            .Children(playerTrackTitle, playerTrackArtist);
        positionLabel = new CommentTextBlock().BindText(currentTime).FontSize(11).Foreground(PlayerSecondaryText)
            .Margin(0, 0, 4, 2).CenterVertical().Right().Column(0);
        durationLabel = new CommentTextBlock().BindText(totalTime).FontSize(11).Foreground(PlayerSecondaryText)
            .Margin(4, 0, 0, 2).CenterVertical().Left().Column(2);
        foreach (var label in new[] { positionLabel, durationLabel })
        {
            label.Opacity = 0;
            label.Transitions = [Transition.Create(UIElement.OpacityProperty, 200, Easing.CubicBezier(0.2, 0, 0, 1))];
        }
        // Fade the labels without removing their fixed columns from the layout.
        playerTimeline = new Grid().Columns("52,*,52").Rows("*").Spacing(0).Children(
            positionLabel,
            new Grid().Columns("*").Rows("*").Height(12).CenterVertical().Column(1).Children(bufferedTrack, progress, loadingTrack),
            durationLabel);
        hoverReveals.Add(new HoverReveal(playerTimeline, visible =>
            { positionLabel.Opacity = durationLabel.Opacity = visible ? 1 : 0; }, () => progress.IsMouseCaptured));
        volumeSlider = ThinSlider().Minimum(0).Maximum(preferences.MaximumVolume).BindValue(volume).Width(72).CenterVertical()
            .OnValueChanged(value => { muted.Value = value == 0; RunSync(ApplyMusicVolume); });
        const double playButtonSize = 34, playGlyphSize = 19;
        playerPlayButton = new ExpandedGlassButton(null, playerBackdrop: playerBackdrop)
            .Initialize(new Grid().Width(playButtonSize).Height(playButtonSize).Columns("*").Rows("*").Children(
                Icons.View("play-solid", playGlyphSize, TrackButtons.OnSurface).Center().BindIsVisible(isPlaying, value => !value),
                Icons.View("pause-solid", playGlyphSize, TrackButtons.OnSurface).Center().BindIsVisible(isPlaying)))
            .Width(playButtonSize).Height(playButtonSize).CornerRadius(playButtonSize / 2).OnClick(() => Run(ToggleAsync));
        ShortcutHint(playerPlayButton, ShortcutAction.Play);
        playerContentFrame = new Border().Height(PlayerBarHeight)
            .Padding(36, 8).Bottom().Child(new Grid().Columns($"*,{PlayerControlsWidth},*").Rows("*").Spacing(12).Children(
            new Grid().Columns("48,Auto,Auto,Auto,Auto").Rows("*").Spacing(6).Left().CenterVertical().Column(0).Children(
                playerArtworkButton.Column(0),
                playerTrackInfo.Column(1),
                heartButton.CenterVertical().Column(2), playerRepostButton.Column(3), share.Column(4)),
            new Grid().Columns("*").Rows("34,18").Spacing(4).CenterVertical().Column(1).Children(
                new StackPanel().Horizontal().Spacing(10).CenterHorizontal().Row(0).Children(
                    ShortcutHint(PlayerButton(Icons.View("skip-back-solid", 18, Color.White), () => Run(() => SkipAsync(-1))), ShortcutAction.Previous).CenterVertical(),
                    playerPlayButton,
                    ShortcutHint(PlayerButton(Icons.View("skip-forward-solid", 18, Color.White), () => Run(() => SkipAsync(1))), ShortcutAction.Next).CenterVertical()),
                playerTimeline.Row(1)),
            new StackPanel().Horizontal().Spacing(12).CenterVertical().Right().Column(2).Children(
                queueButton = ShortcutHint(PlayerButton(Icons.View("queue", 19, Color.White), ToggleCompactQueue, queueOpen), ShortcutAction.Queue),
                ShortcutHint(PlayerButton(Icons.View("shuffle", 19, Color.White), () => shuffle.Value = !shuffle.Value, shuffle), ShortcutAction.Shuffle),
                ShortcutHint(PlayerButton(RepeatIcon(19), CycleRepeat, repeatActive), ShortcutAction.Repeat),
                new StackPanel().Horizontal().Spacing(4).CenterVertical().Children(
                    ShortcutHint(PlayerButton(new Grid().Columns("*").Rows("*").Children(
                        Icons.View("speaker-high", 19, Color.White).CenterHorizontal().CenterVertical().BindIsVisible(muted, value => !value),
                        Icons.View("speaker-slash", 19, Color.White).CenterHorizontal().CenterVertical().BindIsVisible(muted)), ToggleMute), ShortcutAction.Mute),
                    volumeSlider))));
        // The backdrop is shared with the rounded content corners above the player.
        playerBackdrop.Height(0).Bottom().BindIsVisible(playerVisible);
        playerBackdrop.Opacity = 0;
        playerBackdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 250, Easing.CubicBezier(0.2, 0, 0, 1))];
        playerBackdrop.Bind(UIElement.OpacityProperty, playerVisible, visible => visible ? 1d : 0d);
        playerChrome = new Border().Background(Color.Transparent).BorderThickness(0).ClipToBounds()
            .Child(new PlayerBarViewport(playerContentFrame, playerTrackInfo));
        playerChrome.Opacity = 0;
        playerChrome.Height = 0;
        playerChrome.Transitions = [
            Transition.Create(UIElement.OpacityProperty, 250, Easing.CubicBezier(0.2, 0, 0, 1)),
            Transition.Create(FrameworkElement.HeightProperty, 420, Easing.CubicBezier(0.16, 1, 0.3, 1))];
        playerChrome.BindIsVisible(playerVisible);
        playerChrome.Bind(UIElement.OpacityProperty, playerVisible, visible => visible ? 1d : 0d);
        playerChrome.Bind(FrameworkElement.HeightProperty, playerVisible, visible => visible ? PlayerBarHeight : 0d);
        return playerChrome;
    }

    private sealed class PlayerBarViewport : Panel
    {
        private readonly Border frame;
        private readonly FrameworkElement trackInfo;

        internal PlayerBarViewport(Border frame, FrameworkElement trackInfo)
        {
            this.frame = frame;
            this.trackInfo = trackInfo;
            Add(frame);
        }

        protected override Size MeasureContent(Size availableSize)
        {
            var width = Math.Min(1440, availableSize.Width);
            var sideWidth = (width - 72 - PlayerControlsWidth - 24) / 2;
            trackInfo.MaxWidth = Math.Clamp(sideWidth - 48 - 30 - 28 - 28 - 24 - 4, 60, 180);
            frame.Measure(new Size(width, availableSize.Height));
            return new Size(width, frame.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var width = Math.Min(1440, finalSize.Width);
            frame.Arrange(new Rect(Bounds.X + (finalSize.Width - width) / 2, Bounds.Y, width, finalSize.Height));
            return finalSize;
        }
    }

    private static Button PlayerButton(FrameworkElement content, Action action, ObservableValue<bool>? active = null)
    {
        bool hovered = false;
        void Refresh() => content.Opacity = hovered || active?.Value == true ? 1 : PlayerIdleIconOpacity;
        Refresh();
        if (active != null) active.Changed += Refresh;
        content.Transitions = [Transition.Create(UIElement.OpacityProperty, 190, Easing.CubicBezier(0.2, 0, 0, 1))];
        return new Button().Background(Color.Transparent).BorderThickness(0).Content(new Grid().Columns("*").Rows("*")
            .Children(content.CenterHorizontal().CenterVertical())).Padding(0).Width(28).Height(28).CenterVertical().CornerRadius(6)
            .OnMouseEnter(_ => { hovered = true; Refresh(); }).OnMouseLeave(_ => { hovered = false; Refresh(); }).OnClick(action);
    }

    private Slider ThinSlider()
    {
        var slider = new Slider().Height(12).BorderThickness(0).BorderBrush(Color.Transparent)
            .Background(LoadingTrack.RailColor).ThumbBrush(Color.FromArgb(0, 208, 208, 208)).ThumbBorderBrush(Color.Transparent);
        slider.Transitions = [Transition.Create(Slider.ThumbBrushProperty, 180, Easing.CubicBezier(.2, 0, 0, 1))];
        hoverReveals.Add(new HoverReveal(slider, visible =>
            slider.ThumbBrush = Color.FromArgb((byte)(visible ? 255 : 0), 208, 208, 208)));
        return slider;
    }
}
