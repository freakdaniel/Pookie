using Pookie.App.Platform;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum PlayerPanel
{
    /// <summary>No auxiliary panel</summary>
    None,
    /// <summary>Lyrics for the current track</summary>
    Lyrics,
    /// <summary>Upcoming playback entries</summary>
    Queue
}

internal sealed record ExpandedPlayerActions(Func<bool> HasTrack, Func<long> Generation, Func<bool> CanHoldPage,
    Action DismissTooltips, Action CloseMenus, Action ResetCommentPreview, Action RefreshOverview,
    Action<bool> ActivateLyrics, Action UpdateCanvas, Action RefreshCanvas, Action DetachCanvas, Action ResumeCanvas,
    Action ResetCanvas, Func<bool> HasPendingCanvas, Action CancelSeek, Action<Func<Task>> Run);

/// <summary>Coordinates player and side panel transitions, artwork, seeking and focus restoration</summary>
internal sealed class ExpandedPlayerController(Func<Window> window, PlayerWorkspace workspace,
    Border contentSurface, Button playerArtworkButton, Border playerArtworkOverlay, Border playerContentFrame,
    ObservableValue<bool> playerVisible, PlaybackTimeline timeline, List<HoverReveal> hoverReveals,
    ArtworkPresenter covers, Dictionary<ScrollViewer, SmoothScroll> smoothScrolls, Func<CompactTrackRow> createRow,
    Action<CompactTrackRow, SoundCloudTrack?> bindRow, ExpandedPlayerActions actions, CancellationToken token) : IDisposable
{
    private bool disposed;
    internal bool LayoutPrepared { get; private set; }
    internal ExpandedQueueView Queue { get; private set; } = null!;
    internal const double CoverHeaderButtonSize = 38, CoverHeaderInset = 14, CoverHeaderGap = 8, ExpandedVolumeMaxWidth = 160;
    internal ExpandedPlayerBackdrop Backdrop { get; private set; } = null!;
    private const int ExpandMs = 400, CollapseMs = 320, ShowPanelMs = 400, HidePanelMs = 300;
    internal const double CompactControlsFadeEnd = .32;
    private const int ExpandedHeaderHeight = 84;
    private static readonly Func<double, double> CoverTravel = SpringTravel(.1);
    private static readonly Func<double, double> PageTravel = SpringTravel(.2);
    internal readonly AnimationClock Animation = new(TimeSpan.FromMilliseconds(ExpandMs), CoverTravel);
    internal readonly AnimationClock PanelAnimation = new(TimeSpan.FromMilliseconds(ShowPanelMs), CoverTravel);
    internal readonly ObservableValue<bool> QueueActive = new(false), LyricsActive = new(false);
    internal readonly BufferedTrack Buffer = new();
    private readonly LoadingTrack expandedLoading = new();
    internal ExpandedPlayerViewport Host { get; private set; } = null!;
    internal Grid Header { get; private set; } = null!;
    internal StackPanel Metadata = null!;
    internal Grid Timeline = null!;
    internal ExpandedPlayerLayout Layout { get; private set; } = null!;
    internal Border Cover { get; private set; } = null!;
    internal CardShadow CoverShadow { get; private set; } = null!;
    internal Image Artwork { get; private set; } = null!;
    internal Image OutgoingArtwork { get; private set; } = null!;
    private Image stagedExpandedArtwork = null!;
    private Border outgoingExpandedCover = null!;
    internal TransitionContentControl ArtworkFade { get; private set; } = null!;
    internal (IImageSource Source, long Generation)? QueuedArtwork { get; private set; }
    internal CoverGlassBackdrop GlassBackdrop { get; private set; } = null!;
    private CoverGlassBackdrop stagedExpandedGlass = null!;
    internal Slider Progress { get; private set; } = null!;
    internal TextBlock PositionLabel = null!, DurationLabel = null!;
    internal ExpandedGlassSurface Volume { get; private set; } = null!;
    internal Slider VolumeSlider { get; private set; } = null!;
    internal TransitionContentControl Panel { get; private set; } = null!;
    internal FrameworkElement QueueContent { get; private set; } = null!;
    internal FrameworkElement LyricsContent { get; private set; } = null!;
    internal bool IsOpen { get; private set; }
    private bool syncingExpandedProgress;
    internal PlayerPanel Mode { get; private set; }
    internal double Reveal { get; private set; }
    private double expandedFrom, expandedTo, panelFrom, panelTo;
    internal double PanelReveal => Layout.SideAmount;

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

    internal FrameworkElement Build(PlayerBackdrop playerBackdrop, Slider seekSlider, Func<Grid> controls, Func<Grid> header,
        Func<FrameworkElement> lyrics, Action initializeCanvas, ObservableValue<string> title, ObservableValue<string> artist,
        ObservableValue<string> currentTime, ObservableValue<string> totalTime)
    {
        Queue = new(window, covers, smoothScrolls, createRow, bindRow, () => QueueArtworkPaused,
            () => IsOpen && Mode == PlayerPanel.Queue, () => IsOpen && Mode == PlayerPanel.Queue && PanelReveal > .999,
            () => IsOpen && Panel.Content == QueueContent);
        Backdrop = new(playerBackdrop);
        Artwork = new Image().StretchMode(Stretch.UniformToFill);
        OutgoingArtwork = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
        stagedExpandedArtwork = new Image().StretchMode(Stretch.UniformToFill);
        outgoingExpandedCover = new Border().Child(OutgoingArtwork);
        ArtworkFade = new TransitionContentControl { IsHitTestVisible = false };
        ArtworkFade.TransitionCompleted += CompleteExpandedArtworkFade;
        var coverArt = new Grid().Columns("*").Rows("*").Children(Artwork, ArtworkFade);
        GlassBackdrop = new CoverGlassBackdrop(Artwork);
        stagedExpandedGlass = new CoverGlassBackdrop(stagedExpandedArtwork);
        stagedExpandedGlass.Changed += () => { if (!disposed && IsOpen) window().InvalidateVisual(); };
        var transport = controls();
        const double coverRadius = 10, shadowBlur = 44, shadowOffset = 8;
        Cover = new Border().Background(PopupAppearance.Raised).CornerRadius(coverRadius).ClipToBounds()
            .Child(new Grid().Columns("*").Rows("*").Children(coverArt, transport));
        Cover.SizeChanged += args => FitExpandedVolume(args.NewSize.Width);
        hoverReveals.Add(new HoverReveal(Cover, visible =>
            { transport.IsHitTestVisible = visible; transport.Opacity = visible ? 1 : 0; },
            () => VolumeSlider.IsMouseCaptured));

        Progress = seekSlider
            .OnValueChanged(value =>
            {
                if (!syncingExpandedProgress) timeline.Slider.Value = value;
            });
        var shadowPadding = new Thickness(shadowBlur, shadowBlur - shadowOffset, shadowBlur, shadowBlur + shadowOffset);
        CoverShadow = new CardShadow(Cover, shadowBlur, shadowOffset, coverRadius, Color.FromArgb(90, 0, 0, 0),
            softFalloff: true, opaqueCenter: true)
            .Margin(shadowPadding * -1);
        var card = new StackPanel().Vertical().Spacing(0).Children(
            CoverShadow,
            new StackPanel().Vertical().Spacing(5).Margin(0, 22, 0, 20).Ref(out Metadata).Children(
                new TextBlock().BindText(title).Foreground(Color.White).FontSize(20).Bold().CenterHorizontal()
                    .TextTrimming(TextTrimming.CharacterEllipsis),
                new TextBlock().BindText(artist).Foreground(TextAppearance.Secondary).FontSize(14).CenterHorizontal()
                    .TextTrimming(TextTrimming.CharacterEllipsis)),
            new Grid().Columns("*").Rows("12,24").Ref(out Timeline).Children(
                new Grid().Columns("*").Rows("*").Row(0).Children(Buffer, Progress, expandedLoading),
                new Grid().Columns("*,*").Rows("*").Row(1).Children(
                    new TextBlock().BindText(currentTime).FontSize(11).Foreground(TextAppearance.Secondary).Column(0).Ref(out PositionLabel),
                    new TextBlock().BindText(totalTime).FontSize(11).Foreground(TextAppearance.Secondary).Right().Column(1).Ref(out DurationLabel))));
        foreach (var label in new[] { PositionLabel, DurationLabel })
        {
            label.Opacity = 0;
            label.IsHitTestVisible = false;
            label.Transitions = [Transition.Create(UIElement.OpacityProperty, 200, Easing.CubicBezier(.2, 0, 0, 1))];
        }
        hoverReveals.Add(new HoverReveal(Progress, visible =>
            { PositionLabel.Opacity = DurationLabel.Opacity = visible ? 1 : 0; },
            () => Progress.IsMouseCaptured));

        QueueContent = Queue.Build(Backdrop);
        LyricsContent = lyrics();
        Panel = new TransitionContentControl { Transition = ContentTransition.CreateNone() };
        Panel.TransitionCompleted += UpdateQueueArtworkMotion;
        var panelViewport = new Border().ClipToBounds().Child(Panel);
        var cardLayer = new PlayerMotionLayer(card);
        var panelLayer = new PlayerMotionLayer(panelViewport, fadeClippedContent: true);
        Layout = new ExpandedPlayerLayout(cardLayer, panelLayer, Cover, playerArtworkButton, shadowPadding);
        Layout.Add(cardLayer); Layout.Add(panelLayer);
        Header = header();
        Host = new(Backdrop);
        Host.Columns("*").Rows($"{ExpandedHeaderHeight},*").ClipToBounds().Children(
            Backdrop.Row(0).RowSpan(2), Header,
            Layout.Row(1).Margin(24, 0, 24, 32));
        initializeCanvas();
        ApplyReveal(0);
        Host.IsVisible = false;
        Host.IsHitTestVisible = false;
        Animation.TickCallback = amount => ApplyReveal(expandedFrom + (expandedTo - expandedFrom) * amount);
        Animation.CompletedCallback = () =>
        {
            ApplyReveal(expandedTo);
            if (IsOpen)
            {
                workspace.IsVisible = false;
                workspace.PageImage.Release();
                UpdateQueueArtworkMotion();
                if (Panel.Content == null) actions.Run(PrepareQueueViewportAsync);
                return;
            }
            Host.IsVisible = Host.IsHitTestVisible = false;
            actions.RefreshOverview();
            workspace.IsHitTestVisible = workspace.IsEnabled;
            expandedLoading.SetLoading(false);
            KeyboardFocusFeedback.Restore(playerArtworkButton, keyboard: false);
            playerArtworkOverlay.Opacity = playerArtworkButton.IsMouseOver ? 1 : 0;
        };
        PanelAnimation.TickCallback = amount =>
        {
            var side = panelFrom + (panelTo - panelFrom) * amount;
            Layout.SetMotion(Reveal, side);
        };
        PanelAnimation.CompletedCallback = UpdateQueueArtworkMotion;
        timeline.Slider.OnValueChanged(_ => SyncTimeline());
        playerVisible.Changed += OnVisibilityChanged;
        return Host;
    }

    internal void ApplyReveal(double reveal)
    {
        Reveal = Header.Opacity = reveal;
        actions.UpdateCanvas();
        Host.SetReveal(reveal, Layout.ReduceMotion);
        workspace.SetPlayerReveal(Layout.ReduceMotion ? 0 : reveal);
        CoverShadow.ShadowOpacity = Layout.ReduceMotion ? 1 : reveal;
        playerContentFrame.Opacity = Layout.ReduceMotion ? 1 - reveal : Math.Clamp(1 - reveal / CompactControlsFadeEnd, 0, 1);
        // The moving cover takes over the mini cover at its original bounds.
        playerArtworkButton.Opacity = Layout.ReduceMotion || reveal == 0 ? 1 : 0;
        Metadata.Opacity = Math.Clamp((reveal - .38) / .50, 0, 1);
        Timeline.Opacity = Math.Clamp((reveal - .58) / .42, 0, 1);
        Layout.SetMotion(reveal, PanelReveal);
    }

    internal ExpandedGlassSurface BuildVolume(Slider slider, Button mute)
    {
        VolumeSlider = slider;
        VolumeSlider.Opacity = 0;
        VolumeSlider.IsEnabled = false;
        VolumeSlider.Transitions = [.. VolumeSlider.Transitions ?? [],
            Transition.Create(UIElement.OpacityProperty, 170, Easing.CubicBezier(.2, 0, 0, 1))];
        Volume = new ExpandedGlassSurface(GlassBackdrop).Background(Color.Transparent).BorderThickness(0).CornerRadius(CoverHeaderButtonSize / 2)
            .Width(CoverHeaderButtonSize).Height(CoverHeaderButtonSize).Content(new Grid().Columns("38,*").Rows("*").Children(
                mute.Column(0),
                VolumeSlider.Margin(8, 0, 14, 0).Column(1)));
        Volume.Transitions = [Transition.Create(FrameworkElement.WidthProperty, 250, Easing.CubicBezier(.2, 0, 0, 1))];
        hoverReveals.Add(new HoverReveal(Volume, SetVolumeOpen, () => VolumeSlider.IsMouseCaptured));
        return Volume;
    }

    private void FitExpandedVolume(double coverWidth)
    {
        var spaceBeforeShare = (coverWidth - CoverHeaderButtonSize) / 2 - CoverHeaderInset - CoverHeaderGap;
        Volume.MaxWidth = Math.Clamp(spaceBeforeShare, CoverHeaderButtonSize, ExpandedVolumeMaxWidth);
        if (VolumeSlider.IsEnabled) Volume.Width = Volume.MaxWidth;
    }

    internal void SetVolumeOpen(bool open)
    {
        Volume.Width = open ? Volume.MaxWidth : CoverHeaderButtonSize;
        VolumeSlider.Opacity = open ? 1 : 0;
        VolumeSlider.IsEnabled = open;
    }

    internal Button IconButton(string icon, Action action, double size, ObservableValue<bool>? active = null)
        => ActionButton(Icons.View(icon, size > 30 ? 24 : 18, Color.White), action, size, active);

    internal Button ActionButton(FrameworkElement glyph, Action action, double size, ObservableValue<bool>? active = null,
        bool paintSurface = true, bool coverGlass = true)
    {
        var button = new ExpandedGlassButton(coverGlass ? GlassBackdrop : null, paintSurface).Initialize(glyph)
            .Width(size).Height(size).CornerRadius(size / 2).CenterVertical().OnClick(action);
        void Refresh() => button.SetActive(active?.Value == true);
        active?.Changed += Refresh;
        Refresh();
        return button;
    }

    internal void SetOpen(bool open)
    {
        if (disposed || IsOpen == open || open && (!playerVisible.Value || !actions.HasTrack())) return;
        Animation.Stop();
        if (!Host.IsVisible) Layout.ReduceMotion = DesktopMotion.PrefersReducedMotion();
        workspace.PageImage.Release();
        canHoldPlayerPage = open && OperatingSystem.IsLinux() && !Host.IsVisible &&
            !Layout.ReduceMotion && actions.CanHoldPage();
        IsOpen = open;
        actions.DismissTooltips();
        actions.ActivateLyrics(open && Mode == PlayerPanel.Lyrics);
        if (open)
        {
            actions.ResetCommentPreview();
            if (Mode == PlayerPanel.Queue) Queue.Follow();
            if (Mode != PlayerPanel.None && Panel.ContentOpacity < 1)
                SetExpandedPanelContent(Mode, animate: false);
            if (!Host.IsVisible)
            {
                PositionLabel.Opacity = DurationLabel.Opacity = 0;
            }
            Host.IsVisible = Host.IsHitTestVisible = true;
            workspace.IsHitTestVisible = false;
            actions.CloseMenus();
            playerArtworkOverlay.Opacity = 0;
            SyncTimeline();
            actions.RefreshCanvas();
        }
        else
        {
            // The same decoder can continue directly on the track card.
            actions.DetachCanvas();
            if (!workspace.IsVisible)
            {
                workspace.IsVisible = true;
                // Descendant damage can stop at a hidden page. Sample its header glass again on return.
                contentSurface.InvalidateVisual();
            }
            actions.ResumeCanvas();
            actions.CancelSeek(); SetVolumeOpen(false);
            if (ArtworkFade.ContentOpacity == 0) CompleteExpandedArtworkFade();
        }
        expandedFrom = Reveal;
        expandedTo = open ? 1 : 0;
        var duration = Layout.ReduceMotion ? 150 : open ? ExpandMs : CollapseMs;
        Animation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, duration * Math.Abs(expandedTo - expandedFrom)));
        Animation.Start();
        UpdateQueueArtworkMotion();
    }

    internal void TogglePanel(PlayerPanel mode)
    {
        var next = Mode == mode ? PlayerPanel.None : mode;
        if (next != PlayerPanel.None && next != Mode)
            SetExpandedPanelContent(next, animate: IsOpen && Mode != PlayerPanel.None);
        Mode = next;
        QueueActive.Value = next == PlayerPanel.Queue;
        LyricsActive.Value = next == PlayerPanel.Lyrics;
        // Switching visible pages only moves their contents, even during a reveal.
        if (panelTo != (next == PlayerPanel.None ? 0 : 1))
            BeginExpandedPanelMotion(next != PlayerPanel.None);
        UpdateQueueArtworkMotion();
        if (next == PlayerPanel.Queue) Queue.Follow();
        actions.ActivateLyrics(next == PlayerPanel.Lyrics && IsOpen);
    }

    private void SetExpandedPanelContent(PlayerPanel mode, bool animate)
    {
        // A hidden panel has no visible outgoing page. Its reveal belongs to the
        // outer player motion, not a slide from the last retained panel content.
        var content = mode == PlayerPanel.Queue ? QueueContent : LyricsContent;
        if (Panel.Content == content && Panel.ContentOpacity == 1) return;
        Panel.Transition = animate && !Layout.ReduceMotion
            ? ContentTransition.CreateSlide(mode == PlayerPanel.Lyrics ? SlideDirection.Up : SlideDirection.Down,
                durationMs: 300, easing: PageTravel)
            : ContentTransition.CreateNone();
        if (Panel.Content == content) Panel.Content = null;
        Panel.Content = content;
    }

    private void BeginExpandedPanelMotion(bool open)
    {
        panelFrom = PanelReveal;
        panelTo = open ? 1 : 0;
        Layout.SetSideTarget(panelTo);
        if (Layout.ReduceMotion || panelFrom == panelTo)
        {
            PanelAnimation.Stop();
            Layout.SetMotion(Reveal, panelTo);
            return;
        }
        var duration = open ? ShowPanelMs : HidePanelMs;
        PanelAnimation.Duration = TimeSpan.FromMilliseconds(duration * Math.Sqrt(Math.Abs(panelTo - panelFrom)));
        PanelAnimation.Start();
    }

    internal void SyncTimeline()
    {
        if (Progress == null || !Host.IsVisible || syncingExpandedProgress) return;
        syncingExpandedProgress = true;
        try { Progress.Maximum = timeline.Slider.Maximum; Progress.Value = timeline.Slider.Value; }
        finally { syncingExpandedProgress = false; }
        expandedLoading.IsVisible = timeline.Loading.IsVisible;
        expandedLoading.SetLoading(timeline.Loading.IsVisible);
        Progress.IsVisible = Buffer.IsVisible = !timeline.Loading.IsVisible;
    }

    private void Reset()
    {
        workspace.PageImage.Release();
        actions.ResetCanvas();
        actions.ActivateLyrics(false);
        Animation.Stop(); PanelAnimation.Stop();
        if (Host.IsVisible) workspace.IsVisible = true;
        IsOpen = false; Reveal = expandedFrom = expandedTo = panelFrom = panelTo = 0;
        Mode = PlayerPanel.None;
        UpdateQueueArtworkMotion();
        QueueActive.Value = LyricsActive.Value = false;
        PositionLabel.Opacity = DurationLabel.Opacity = 0;
        SetVolumeOpen(false);
        Layout.SetSideTarget(0);
        Layout.SetMotion(0, 0);
        ApplyReveal(0);
        Host.IsVisible = Host.IsHitTestVisible = false;
        if (!disposed) actions.RefreshOverview();
        expandedLoading.SetLoading(false); Buffer.Reset();
        ResetExpandedArtwork();
        workspace.IsHitTestVisible = workspace.IsEnabled;
    }

    internal void SetArtwork(IImageSource source, long generation)
    {
        if (ArtworkFade.ContentOpacity > 0 || IsOpen && Artwork.Source is not null)
        {
            QueuedArtwork = (source, generation);
            window().InvalidateVisual();
            return;
        }
        QueuedArtwork = null;
        if (ReferenceEquals(Artwork.Source, source)) return;
        Artwork.Source = source;
        GlassBackdrop.RefreshArtwork(keepCurrent: true);
    }

    internal void RefreshArtworkGlass()
    {
        if (ArtworkFade.ContentOpacity > 0)
        {
            // Both refraction textures are ready. Redraw the glass with the same
            // eased alpha as the outgoing cover without capturing another frame.
            GlassBackdrop.RefreshBlend();
            return;
        }
        // Capture once the opening motion settles, using the arranged cover.
        if (!IsOpen || Animation.IsRunning) return;
        GlassBackdrop.Prepare();
        if (QueuedArtwork is not { } next) return;
        if (next.Generation != actions.Generation() || ReferenceEquals(Artwork.Source, next.Source))
        {
            QueuedArtwork = null;
            return;
        }
        var bounds = Artwork.Bounds;
        if (bounds.IsEmpty) return;
        stagedExpandedArtwork.Source = next.Source;
        stagedExpandedArtwork.Measure(bounds.Size);
        stagedExpandedArtwork.Arrange(bounds);
        stagedExpandedGlass.RefreshArtwork(keepCurrent: true);
        stagedExpandedGlass.Prepare();
        if (!stagedExpandedGlass.IsCurrent || !GlassBackdrop.IsCurrent) return;

        QueuedArtwork = null;
        var previous = Artwork.Source;
        if (previous != null) ArtworkTransition.Show(ArtworkFade, outgoingExpandedCover, OutgoingArtwork, previous, PopupAppearance.Raised);
        Artwork.Source = next.Source;
        GlassBackdrop.BeginBlend(stagedExpandedGlass, () => ArtworkFade.ContentOpacity);
        stagedExpandedArtwork.Source = null;
    }

    private void CompleteExpandedArtworkFade()
    {
        OutgoingArtwork.Source = null;
        GlassBackdrop.EndBlend(stagedExpandedGlass);
        if (!IsOpen && QueuedArtwork is { } next && next.Generation == actions.Generation())
            SetArtwork(next.Source, next.Generation);
    }

    private void ResetExpandedArtwork()
    {
        QueuedArtwork = null;
        if (ArtworkFade.ContentOpacity > 0)
        {
            ArtworkFade.Transition = ContentTransition.CreateNone();
            ArtworkFade.Content = outgoingExpandedCover;
            ArtworkFade.Content = null;
        }
        stagedExpandedArtwork.Source = OutgoingArtwork.Source = Artwork.Source = null;
        stagedExpandedGlass.Reset();
        GlassBackdrop.Reset();
    }

    private bool canHoldPlayerPage;
    private bool preparingQueue;
    private TaskCompletionSource? queueSlideFinished;
    internal bool WaitingForSlide => queueSlideFinished != null;

    // Begin on the retained page, then reuse only the strip above the opaque
    // player. The leading edge moves monotonically until close or reversal.
    internal bool PresentPlayerDirectly(DisplayMetrics display, bool dialogVisible, bool canvasVisible)
    {
        if (!IsOpen) return false;
        var unobstructed = !dialogVisible && !InAppPopup.IsPresenting(window());
        if (!Animation.IsRunning)
        {
            // Keep the same target across the outgoing video, the fallback
            // gradient and the next video while the lyrics are in motion.
            return unobstructed && !workspace.IsVisible && (canvasVisible || Mode == PlayerPanel.Lyrics ||
                (preparingQueue || PanelAnimation.IsRunning) && Panel.Content == QueueContent);
        }

        if (!canHoldPlayerPage || Reveal <= 0) return false;
        var frame = WindowPresentation.RetainedFrame(window());
        if (!unobstructed || frame == null || frame.PixelWidth != display.RenderWidth ||
            frame.PixelHeight != display.RenderHeight || Math.Abs(frame.DpiScale - window().DpiScale) >= .0001 ||
            (workspace.PageImage.Source is { } held ? held != frame : WindowPresentation.PresentedFrameLost(window())))
        {
            canHoldPlayerPage = false;
            workspace.PageImage.Release();
            return false;
        }
        if (workspace.PageImage.Source == null) workspace.PageImage.Hold(window(), frame);
        return true;
    }

    // Let an immediate close or panel selection win before realizing the hidden first viewport.
    private async Task PrepareQueueViewportAsync()
    {
        await Task.Delay(50, token);
        Application.Current.Dispatcher!.BeginInvoke(DispatcherPriority.Idle, () =>
        {
            if (disposed || !IsOpen || Animation.IsRunning || Panel.Content != null) return;
            SetExpandedPanelContent(PlayerPanel.Queue, animate: false);
            preparingQueue = true;
            Layout.PreparePanel();
            window().FrameRendered += FinishQueuePreparation;
        });
    }

    private void FinishQueuePreparation()
    {
        window().FrameRendered -= FinishQueuePreparation;
        preparingQueue = false;
        // Paint the edge mask once on the direct target before the first
        // fallback to the gradient. Leave the slot free during video playback
        // so opening lyrics doesn't have to detach the queue on the input frame.
        if (Mode == PlayerPanel.None && Panel.Content == QueueContent &&
            (Backdrop.Canvas.Amount > 0 || actions.HasPendingCanvas()))
            Panel.Content = null;
    }

    // A skeleton or a cover crossfade dirties a cached row every frame. Keep loading
    // the images, but don't animate each thumbnail while moving the whole viewport.
    private bool QueueArtworkPaused => !IsOpen || Mode != PlayerPanel.Queue ||
        Animation.IsRunning || PanelAnimation.IsRunning || Panel.ContentOpacity < 1;

    private void UpdateQueueArtworkMotion()
    {
        if (!PanelAnimation.IsRunning)
        {
            queueSlideFinished?.TrySetResult();
            queueSlideFinished = null;
        }
        Queue.PauseArtwork(QueueArtworkPaused);
    }


    internal void WarmUp(double scale)
    {
        if (!Host.IsVisible)
        {
            // Prepare the same two slots as the expanded viewport. No player
            // visibility, playback state or animation clock changes here.
            var viewportWidth = window().ClientSize.Width;
            var height = Math.Max(0, window().ClientSize.Height - ExpandedHeaderHeight);
            Header.Measure(new Size(viewportWidth, ExpandedHeaderHeight));
            Header.Arrange(new Rect(0, 0, viewportWidth, ExpandedHeaderHeight));
            Layout.Measure(new Size(viewportWidth, height));
            Layout.Arrange(new Rect(0, ExpandedHeaderHeight, viewportWidth, height));

            if (LayoutPrepared) return;
            LayoutPrepared = true;
            // Rasterize the two immutable SVGs at their arranged sizes before
            // the first frame that switches to direct presentation. Skip the
            // glass itself: the background here is not the live player.
            using var header = new DialogSnapshot(window().GraphicsFactory, Header.Bounds, scale);
            header.Capture(context => VisualTree.Visit(Header, child =>
            {
                if (child is Image icon) icon.Render(context);
            }), Color.Transparent);
        }
    }

    private void OnVisibilityChanged()
    {
        if (!playerVisible.Value) Reset();
    }

    internal Task WaitForSlideAsync(Grid row)
    {
        if (!PanelAnimation.IsRunning || !Queue.Rows.ContainsKey(row)) return Task.CompletedTask;
        queueSlideFinished ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        return queueSlideFinished.Task.WaitAsync(token);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        playerVisible.Changed -= OnVisibilityChanged;
        window().FrameRendered -= FinishQueuePreparation;
        Reset();
        Queue.Dispose();
    }
}
