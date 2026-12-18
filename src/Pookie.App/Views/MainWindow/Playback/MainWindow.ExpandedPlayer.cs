using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private enum PlayerPanel { None, Lyrics, Queue }
    private const double CoverHeaderButtonSize = 38, CoverHeaderInset = 14, CoverHeaderGap = 8, ExpandedVolumeMaxWidth = 160;
    private ExpandedPlayerBackdrop expandedBackdrop = null!;
    private const int ExpandMs = 400, CollapseMs = 320, ShowPanelMs = 400, HidePanelMs = 300;
    private const double CompactControlsFadeEnd = .32;
    private const int ExpandedHeaderHeight = 84;
    private static readonly Func<double, double> CoverTravel = SpringTravel(.1);
    private static readonly Func<double, double> PageTravel = SpringTravel(.2);
    private readonly AnimationClock expandedAnimation = new(TimeSpan.FromMilliseconds(ExpandMs), CoverTravel);
    private readonly AnimationClock panelAnimation = new(TimeSpan.FromMilliseconds(ShowPanelMs), CoverTravel);
    private readonly ObservableValue<bool> expandedQueueActive = new(false), expandedLyricsActive = new(false);
    private readonly BufferedTrack expandedBuffer = new();
    private readonly LoadingTrack expandedLoading = new();
    private ExpandedPlayerViewport expandedHost = null!;
    private Grid expandedHeader = null!;
    private StackPanel expandedMetadata = null!;
    private Grid expandedTimeline = null!;
    private ExpandedPlayerLayout expandedLayout = null!;
    private Border expandedCover = null!;
    private CardShadow expandedCoverShadow = null!;
    private Image expandedArtwork = null!;
    private Image outgoingExpandedArtwork = null!;
    private Image stagedExpandedArtwork = null!;
    private Border outgoingExpandedCover = null!;
    private TransitionContentControl expandedArtworkFade = null!;
    private (IImageSource Source, long Generation)? queuedExpandedArtwork;
    private static readonly ContentTransition ExpandedArtworkFade = ContentTransition.CreateFade(240);
    private CoverGlassBackdrop expandedGlassBackdrop = null!;
    private CoverGlassBackdrop stagedExpandedGlass = null!;
    private Slider expandedProgress = null!;
    private TextBlock expandedPositionLabel = null!, expandedDurationLabel = null!;
    private ExpandedGlassSurface expandedVolume = null!;
    private Slider expandedVolumeSlider = null!;
    private ItemsControl expandedQueue = null!;
    private readonly Dictionary<Grid, CompactTrackRow> expandedQueueRows = [];
    private SoundCloudTrack[] expandedUpcoming = [];
    private TransitionContentControl expandedPanel = null!;
    private FrameworkElement expandedQueueContent = null!, expandedLyricsContent = null!;
    private bool expandedOpen, syncingExpandedProgress;
    private PlayerPanel expandedPanelMode;
    private double expandedReveal, expandedFrom, expandedTo, panelFrom, panelTo;
    private double panelReveal => expandedLayout.SideAmount;

    // Scale the first swing of a damped spring to end at its first turning point.
    // Both endpoints have zero velocity and the cover never has to bounce back.
    private static Func<double, double> SpringTravel(double overshoot)
    {
        var decay = -Math.Log(overshoot);
        return t =>
        {
            if (t <= 0 || t >= 1) return Math.Clamp(t, 0, 1);
            var (sin, cos) = Math.SinCos(Math.PI * t);
            return (1 - Math.Exp(-decay * t) * (cos + decay / Math.PI * sin)) / (1 + overshoot);
        };
    }

    private FrameworkElement ExpandedPlayer()
    {
        expandedBackdrop = new(playerBackdrop);
        expandedArtwork = new Image().StretchMode(Stretch.UniformToFill);
        outgoingExpandedArtwork = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
        stagedExpandedArtwork = new Image().StretchMode(Stretch.UniformToFill);
        outgoingExpandedCover = new Border().Child(outgoingExpandedArtwork);
        expandedArtworkFade = new TransitionContentControl { IsHitTestVisible = false };
        expandedArtworkFade.TransitionCompleted += CompleteExpandedArtworkFade;
        var coverArt = new Grid().Columns("*").Rows("*").Children(expandedArtwork, expandedArtworkFade);
        expandedGlassBackdrop = new CoverGlassBackdrop(expandedArtwork);
        stagedExpandedGlass = new CoverGlassBackdrop(stagedExpandedArtwork);
        stagedExpandedGlass.Changed += () => { if (!disposed && expandedOpen) Window.InvalidateVisual(); };
        var transport = new Grid().Columns("*").Rows("*");
        transport.Opacity = 0;
        transport.IsHitTestVisible = false;
        transport.Transitions = [Transition.Create(UIElement.OpacityProperty, 220, Easing.CubicBezier(.2, 0, 0, 1))];
        var coverControls = new StackPanel().Horizontal().Spacing(22).CenterHorizontal().CenterVertical().Children(
            ShortcutHint(ExpandedIconButton("skip-back-solid", () => Run(() => SkipAsync(-1)), 42), ShortcutAction.Previous),
            ShortcutHint(ExpandedActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("play-solid", 28, Color.White).Center().BindIsVisible(isPlaying, value => !value),
                    Icons.View("pause-solid", 28, Color.White).Center().BindIsVisible(isPlaying)),
                () => Run(ToggleAsync), 60), ShortcutAction.Play),
            ShortcutHint(ExpandedIconButton("skip-forward-solid", () => Run(() => SkipAsync(1)), 42), ShortcutAction.Next));
        var like = ExpandedActionButton(new Grid().Columns("*").Rows("*").Children(
                Icons.View("heart", 24, Color.White).Center().BindIsVisible(isLiked, value => !value),
                Icons.View("heart-filled", 24, TrackButtons.OnSelected).Center().BindIsVisible(isLiked)),
            () => Run(ToggleLikeAsync), 38, isLiked).BindIsEnabled(likeAvailable);
        ShortcutHint(like, ShortcutAction.Like);
        void RefreshLikePending() => ((ExpandedGlassButton)like).SetPending(current != null && IsLikePending(current));
        isLiked.Changed += RefreshLikePending;
        likeAvailable.Changed += RefreshLikePending;
        RefreshLikePending();
        var repost = ExpandedActionButton(PlayerRepostGlyph(24, Color.White),
            () => Run(ToggleCurrentTrackRepostAsync), 38, isReposted).BindIsEnabled(repostAvailable);
        ((ExpandedGlassButton)like).Connect(true);
        ((ExpandedGlassButton)repost).Connect(false, TrackButtons.RepostedSurface);
        var share = expandedShareButton = ExpandedActionButton(Icons.View("arrow-square-out", 22, Color.White),
            () => { if (current is { } track) OpenShare(Pookie.SoundCloud.LibraryItem.FromTrack(track)); }, CoverHeaderButtonSize);
        var shuffleControl = ExpandedIconButton("shuffle", () => shuffle.Value = !shuffle.Value, 38, shuffle);
        var repeatControl = ExpandedActionButton(RepeatIcon(21), CycleRepeat, 38, repeatActive);
        ShortcutHint(shuffleControl, ShortcutAction.Shuffle);
        ShortcutHint(repeatControl, ShortcutAction.Repeat);
        var playbackTint = Color.FromRgb(28, 76, 76);
        ((ExpandedGlassButton)shuffleControl).Connect(true, playbackTint);
        ((ExpandedGlassButton)repeatControl).Connect(false, playbackTint);
        transport.Children(
            new Border().Background(Color.FromArgb(100, 0, 0, 0)).IsHitTestVisible(false),
            coverControls,
            ExpandedVolumeControl().Left().Top().Margin(CoverHeaderInset),
            share.CenterHorizontal().Top().Margin(0, CoverHeaderInset),
            ShortcutHint(ExpandedIconButton("queue", () => ToggleExpandedPanel(PlayerPanel.Queue), CoverHeaderButtonSize, expandedQueueActive), ShortcutAction.Queue)
                .Right().Top().Margin(CoverHeaderInset),
            new Grid().Columns("*,*,*").Rows("*").Height(42).Bottom().Margin(16).Children(
                new StackPanel().Horizontal().Spacing(2).Left().Column(0).Children(shuffleControl, repeatControl),
                ShortcutHint(ExpandedIconButton("text-align-left", () => ToggleExpandedPanel(PlayerPanel.Lyrics), 38, expandedLyricsActive), ShortcutAction.Lyrics).CenterHorizontal().Column(1),
                new StackPanel().Horizontal().Spacing(2).Right().Column(2).Children(like, repost)));
        const double coverRadius = 10, shadowBlur = 44, shadowOffset = 8;
        expandedCover = new Border().Background(Raised).CornerRadius(coverRadius).ClipToBounds()
            .Child(new Grid().Columns("*").Rows("*").Children(coverArt, transport));
        expandedCover.SizeChanged += args => FitExpandedVolume(args.NewSize.Width);
        hoverReveals.Add(new HoverReveal(expandedCover, visible =>
            { transport.IsHitTestVisible = visible; transport.Opacity = visible ? 1 : 0; },
            () => expandedVolumeSlider.IsMouseCaptured));

        expandedProgress = ThinSlider().Background(Color.Transparent).Minimum(0).Maximum(1)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) EndSeekDrag(); })
            .OnValueChanged(value =>
            {
                if (!syncingExpandedProgress) progress.Value = value;
            });
        var shadowPadding = new Thickness(shadowBlur, shadowBlur - shadowOffset, shadowBlur, shadowBlur + shadowOffset);
        expandedCoverShadow = new CardShadow(expandedCover, shadowBlur, shadowOffset, coverRadius, Color.FromArgb(90, 0, 0, 0),
            softFalloff: true, opaqueCenter: true)
            .Margin(shadowPadding * -1);
        var card = new StackPanel().Vertical().Spacing(0).Children(
            expandedCoverShadow,
            new StackPanel().Vertical().Spacing(5).Margin(0, 22, 0, 20).Ref(out expandedMetadata).Children(
                new TextBlock().BindText(title).Foreground(Color.White).FontSize(20).Bold().CenterHorizontal()
                    .TextTrimming(TextTrimming.CharacterEllipsis),
                new TextBlock().BindText(artist).Foreground(PlayerSecondaryText).FontSize(14).CenterHorizontal()
                    .TextTrimming(TextTrimming.CharacterEllipsis)),
            new Grid().Columns("*").Rows("12,24").Ref(out expandedTimeline).Children(
                new Grid().Columns("*").Rows("*").Row(0).Children(expandedBuffer, expandedProgress, expandedLoading),
                new Grid().Columns("*,*").Rows("*").Row(1).Children(
                    new TextBlock().BindText(currentTime).FontSize(11).Foreground(PlayerSecondaryText).Column(0).Ref(out expandedPositionLabel),
                    new TextBlock().BindText(totalTime).FontSize(11).Foreground(PlayerSecondaryText).Right().Column(1).Ref(out expandedDurationLabel))));
        foreach (var label in new[] { expandedPositionLabel, expandedDurationLabel })
        {
            label.Opacity = 0;
            label.IsHitTestVisible = false;
            label.Transitions = [Transition.Create(UIElement.OpacityProperty, 200, Easing.CubicBezier(.2, 0, 0, 1))];
        }
        hoverReveals.Add(new HoverReveal(expandedProgress, visible =>
            { expandedPositionLabel.Opacity = expandedDurationLabel.Opacity = visible ? 1 : 0; },
            () => expandedProgress.IsMouseCaptured));

        expandedQueueContent = ExpandedQueuePanel();
        expandedLyricsContent = LyricsPanel();
        expandedPanel = new TransitionContentControl { Transition = ContentTransition.CreateNone() };
        expandedPanel.TransitionCompleted += UpdateQueueArtworkMotion;
        var panelViewport = new Border().ClipToBounds().Child(expandedPanel);
        var cardLayer = new PlayerMotionLayer(card);
        var panelLayer = new PlayerMotionLayer(panelViewport, fadeClippedContent: true);
        expandedLayout = new ExpandedPlayerLayout(cardLayer, panelLayer, expandedCover, playerArtworkButton, shadowPadding);
        expandedLayout.Add(cardLayer); expandedLayout.Add(panelLayer);
        expandedHeader = new Grid().Columns("*,Auto").Rows("*").Padding(36, 20).Row(0).Children(
            Icons.LogoView(26, 25).Left().CenterVertical().Column(0),
            ShortcutHint(ExpandedActionButton(Icons.View("x", 24, Color.White), () => SetExpandedPlayer(false), 44, coverGlass: false),
                ShortcutAction.Expand, UiText.Get("player.collapse")).Right().Column(1));
        expandedHost = new(expandedBackdrop);
        expandedHost.Columns("*").Rows($"{ExpandedHeaderHeight},*").ClipToBounds().Children(
            expandedBackdrop.Row(0).RowSpan(2), expandedHeader,
            expandedLayout.Row(1).Margin(24, 0, 24, 32));
        InitializeCanvas();
        ApplyExpandedReveal(0);
        expandedHost.IsVisible = false;
        expandedHost.IsHitTestVisible = false;
        expandedAnimation.TickCallback = amount => ApplyExpandedReveal(expandedFrom + (expandedTo - expandedFrom) * amount);
        expandedAnimation.CompletedCallback = () =>
        {
            ApplyExpandedReveal(expandedTo);
            if (expandedOpen)
            {
                workspace.IsVisible = false;
                workspace.PageImage.Release();
                UpdateQueueArtworkMotion();
                if (expandedPanel.Content == null) Run(PrepareQueueViewportAsync);
                return;
            }
            expandedHost.IsVisible = expandedHost.IsHitTestVisible = false;
            RefreshPendingOverview();
            workspace.IsHitTestVisible = workspace.IsEnabled;
            expandedLoading.SetLoading(false);
            KeyboardFocusFeedback.Restore(playerArtworkButton, keyboard: false);
            playerArtworkOverlay.Opacity = playerArtworkButton.IsMouseOver ? 1 : 0;
        };
        panelAnimation.TickCallback = amount =>
        {
            var side = panelFrom + (panelTo - panelFrom) * amount;
            expandedLayout.SetMotion(expandedReveal, side);
        };
        panelAnimation.CompletedCallback = UpdateQueueArtworkMotion;
        progress.OnValueChanged(_ => SyncExpandedTimeline());
        playerVisible.Changed += () => { if (!playerVisible.Value) ResetExpandedPlayer(); };
        return expandedHost;
    }

    private void ApplyExpandedReveal(double reveal)
    {
        expandedReveal = expandedHeader.Opacity = reveal;
        if (canvasAmount > 0) SetCanvasAmount(canvasAmount);
        expandedHost.SetReveal(reveal, expandedLayout.ReduceMotion);
        workspace.SetPlayerReveal(expandedLayout.ReduceMotion ? 0 : reveal);
        expandedCoverShadow.ShadowOpacity = expandedLayout.ReduceMotion ? 1 : reveal;
        playerContentFrame.Opacity = expandedLayout.ReduceMotion ? 1 - reveal : Math.Clamp(1 - reveal / CompactControlsFadeEnd, 0, 1);
        // The moving cover takes over the mini cover at its original bounds.
        playerArtworkButton.Opacity = expandedLayout.ReduceMotion || reveal == 0 ? 1 : 0;
        expandedMetadata.Opacity = Math.Clamp((reveal - .38) / .50, 0, 1);
        expandedTimeline.Opacity = Math.Clamp((reveal - .58) / .42, 0, 1);
        expandedLayout.SetMotion(reveal, panelReveal);
    }

    private ExpandedGlassSurface ExpandedVolumeControl()
    {
        expandedVolumeSlider = ThinSlider().Minimum(0).Maximum(preferences.MaximumVolume).BindValue(volume).CenterVertical();
        expandedVolumeSlider.Opacity = 0;
        expandedVolumeSlider.IsEnabled = false;
        expandedVolumeSlider.Transitions = [.. expandedVolumeSlider.Transitions ?? [],
            Transition.Create(UIElement.OpacityProperty, 170, Easing.CubicBezier(.2, 0, 0, 1))];
        expandedVolume = new ExpandedGlassSurface(expandedGlassBackdrop).Background(Color.Transparent).BorderThickness(0).CornerRadius(CoverHeaderButtonSize / 2)
            .Width(CoverHeaderButtonSize).Height(CoverHeaderButtonSize).Content(new Grid().Columns("38,*").Rows("*").Children(
                ShortcutHint(ExpandedActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("speaker-high", 20, Color.White).Center().BindIsVisible(muted, value => !value),
                    Icons.View("speaker-slash", 20, Color.White).Center().BindIsVisible(muted)), ToggleMute, CoverHeaderButtonSize, paintSurface: false), ShortcutAction.Mute).Column(0),
                expandedVolumeSlider.Margin(8, 0, 14, 0).Column(1)));
        expandedVolume.Transitions = [Transition.Create(FrameworkElement.WidthProperty, 250, Easing.CubicBezier(.2, 0, 0, 1))];
        hoverReveals.Add(new HoverReveal(expandedVolume, SetExpandedVolumeOpen, () => expandedVolumeSlider.IsMouseCaptured));
        return expandedVolume;
    }

    private void FitExpandedVolume(double coverWidth)
    {
        var spaceBeforeShare = (coverWidth - CoverHeaderButtonSize) / 2 - CoverHeaderInset - CoverHeaderGap;
        expandedVolume.MaxWidth = Math.Clamp(spaceBeforeShare, CoverHeaderButtonSize, ExpandedVolumeMaxWidth);
        if (expandedVolumeSlider.IsEnabled) expandedVolume.Width = expandedVolume.MaxWidth;
    }

    private void SetExpandedVolumeOpen(bool open)
    {
        expandedVolume.Width = open ? expandedVolume.MaxWidth : CoverHeaderButtonSize;
        expandedVolumeSlider.Opacity = open ? 1 : 0;
        expandedVolumeSlider.IsEnabled = open;
    }

    private Button ExpandedIconButton(string icon, Action action, double size, ObservableValue<bool>? active = null)
        => ExpandedActionButton(Icons.View(icon, size > 30 ? 24 : 18, Color.White), action, size, active);

    private Button ExpandedActionButton(FrameworkElement glyph, Action action, double size, ObservableValue<bool>? active = null,
        bool paintSurface = true, bool coverGlass = true)
    {
        var button = new ExpandedGlassButton(coverGlass ? expandedGlassBackdrop : null, paintSurface).Initialize(glyph)
            .Width(size).Height(size).CornerRadius(size / 2).CenterVertical().OnClick(action);
        void Refresh() => button.SetActive(active?.Value == true);
        if (active != null) active.Changed += Refresh;
        Refresh();
        return button;
    }

    private void SetExpandedPlayer(bool open)
    {
        if (disposed || expandedOpen == open || open && (!playerVisible.Value || current == null)) return;
        expandedAnimation.Stop();
        if (!expandedHost.IsVisible) expandedLayout.ReduceMotion = DesktopMotion.PrefersReducedMotion();
        workspace.PageImage.Release();
        canHoldPlayerPage = open && OperatingSystem.IsLinux() && !expandedHost.IsVisible &&
            !expandedLayout.ReduceMotion && !TrackScrollInMotion() && !queueOpen.Value && !profileOpen.Value;
        expandedOpen = open;
        tooltipLayer.Dismiss();
        SetLyricsPanelActive(open && expandedPanelMode == PlayerPanel.Lyrics);
        if (open)
        {
            ResetTrackCommentPreview();
            if (expandedPanelMode == PlayerPanel.Queue) FollowExpandedQueue();
            if (expandedPanelMode != PlayerPanel.None && expandedPanel.ContentOpacity < 1)
                SetExpandedPanelContent(expandedPanelMode, animate: false);
            if (!expandedHost.IsVisible)
            {
                expandedPositionLabel.Opacity = expandedDurationLabel.Opacity = 0;
            }
            expandedHost.IsVisible = expandedHost.IsHitTestVisible = true;
            workspace.IsHitTestVisible = false;
            queueOpen.Value = profileOpen.Value = false;
            playerArtworkOverlay.Opacity = 0;
            SyncExpandedTimeline();
            RefreshCanvas();
        }
        else
        {
            // The same decoder can continue directly on the track card.
            if (decodingCanvas == null || decodingCanvas != trackCanvas) StopCanvasPlayback();
            if (!workspace.IsVisible)
            {
                workspace.IsVisible = true;
                // Descendant damage can stop at a hidden page. Sample its header glass again on return.
                contentSurface.InvalidateVisual();
            }
            if (page.Value == Page.Track) ObserveTrackCanvasViewport();
            wakeCanvas?.Invoke();
            CancelSeek(); SetExpandedVolumeOpen(false);
            if (expandedArtworkFade.ContentOpacity == 0) CompleteExpandedArtworkFade();
        }
        expandedFrom = expandedReveal;
        expandedTo = open ? 1 : 0;
        var duration = expandedLayout.ReduceMotion ? 150 : open ? ExpandMs : CollapseMs;
        expandedAnimation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, duration * Math.Abs(expandedTo - expandedFrom)));
        expandedAnimation.Start();
        UpdateQueueArtworkMotion();
    }

    private void ToggleExpandedPanel(PlayerPanel mode)
    {
        var next = expandedPanelMode == mode ? PlayerPanel.None : mode;
        if (next != PlayerPanel.None && next != expandedPanelMode)
            SetExpandedPanelContent(next, animate: expandedOpen && expandedPanelMode != PlayerPanel.None);
        expandedPanelMode = next;
        expandedQueueActive.Value = next == PlayerPanel.Queue;
        expandedLyricsActive.Value = next == PlayerPanel.Lyrics;
        // Switching visible pages only moves their contents, even during a reveal.
        if (panelTo != (next == PlayerPanel.None ? 0 : 1))
            BeginExpandedPanelMotion(next != PlayerPanel.None);
        UpdateQueueArtworkMotion();
        if (next == PlayerPanel.Queue) FollowExpandedQueue();
        SetLyricsPanelActive(next == PlayerPanel.Lyrics && expandedOpen);
    }

    private void SetExpandedPanelContent(PlayerPanel mode, bool animate)
    {
        // A hidden panel has no visible outgoing page. Its reveal belongs to the
        // outer player motion, not a slide from the last retained panel content.
        var content = mode == PlayerPanel.Queue ? expandedQueueContent : expandedLyricsContent;
        if (expandedPanel.Content == content && expandedPanel.ContentOpacity == 1) return;
        expandedPanel.Transition = animate && !expandedLayout.ReduceMotion
            ? ContentTransition.CreateSlide(mode == PlayerPanel.Lyrics ? SlideDirection.Up : SlideDirection.Down,
                durationMs: 300, easing: PageTravel)
            : ContentTransition.CreateNone();
        if (expandedPanel.Content == content) expandedPanel.Content = null;
        expandedPanel.Content = content;
    }

    private void BeginExpandedPanelMotion(bool open)
    {
        panelFrom = panelReveal;
        panelTo = open ? 1 : 0;
        expandedLayout.SetSideTarget(panelTo);
        if (expandedLayout.ReduceMotion || panelFrom == panelTo)
        {
            panelAnimation.Stop();
            expandedLayout.SetMotion(expandedReveal, panelTo);
            return;
        }
        var duration = open ? ShowPanelMs : HidePanelMs;
        panelAnimation.Duration = TimeSpan.FromMilliseconds(duration * Math.Sqrt(Math.Abs(panelTo - panelFrom)));
        panelAnimation.Start();
    }

    private void SyncExpandedTimeline()
    {
        if (expandedProgress == null || !expandedHost.IsVisible || syncingExpandedProgress) return;
        syncingExpandedProgress = true;
        try { expandedProgress.Maximum = progress.Maximum; expandedProgress.Value = progress.Value; }
        finally { syncingExpandedProgress = false; }
        expandedLoading.IsVisible = loadingTrack.IsVisible;
        expandedLoading.SetLoading(loadingTrack.IsVisible);
        expandedProgress.IsVisible = expandedBuffer.IsVisible = !loadingTrack.IsVisible;
    }

    private void ResetExpandedPlayer()
    {
        workspace.PageImage.Release();
        StopCanvas(reset: true);
        SetLyricsPanelActive(false);
        expandedAnimation.Stop(); panelAnimation.Stop();
        if (expandedHost.IsVisible) workspace.IsVisible = true;
        expandedOpen = false; expandedReveal = expandedFrom = expandedTo = panelFrom = panelTo = 0;
        expandedPanelMode = PlayerPanel.None;
        UpdateQueueArtworkMotion();
        expandedQueueActive.Value = expandedLyricsActive.Value = false;
        expandedPositionLabel.Opacity = expandedDurationLabel.Opacity = 0;
        SetExpandedVolumeOpen(false);
        expandedLayout.SetSideTarget(0);
        expandedLayout.SetMotion(0, 0);
        ApplyExpandedReveal(0);
        expandedHost.IsVisible = expandedHost.IsHitTestVisible = false;
        if (!disposed) RefreshPendingOverview();
        expandedLoading.SetLoading(false); expandedBuffer.Reset();
        ResetExpandedArtwork();
        workspace.IsHitTestVisible = workspace.IsEnabled;
    }
}
