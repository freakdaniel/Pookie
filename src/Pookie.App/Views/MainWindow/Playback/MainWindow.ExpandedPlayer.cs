using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private ExpandedPlayerController fullPlayer = null!;

    private FrameworkElement ExpandedPlayer()
    {
        var actions = new ExpandedPlayerActions(
            HasTrack: () => current != null, Generation: () => playGeneration,
            CanHoldPage: () => !TrackScrollInMotion() && !queueOpen.Value && !profileOpen.Value,
            DismissTooltips: () => tooltipLayer.Dismiss(), CloseMenus: () => queueOpen.Value = profileOpen.Value = false,
            ResetCommentPreview: trackDetails.Comments.ResetPreview, RefreshOverview: RefreshPendingOverview,
            ActivateLyrics: lyricPanel.SetActive,
            UpdateCanvas: () => { if (canvasAmount > 0) SetCanvasAmount(canvasAmount); },
            RefreshCanvas: RefreshCanvas,
            DetachCanvas: () => { if (decodingCanvas == null || decodingCanvas != trackCanvas) StopCanvasPlayback(); },
            ResumeCanvas: () => { if (page.Value == Page.Track) ObserveTrackCanvasViewport(); wakeCanvas?.Invoke(); },
            ResetCanvas: () => StopCanvas(reset: true), CancelSeek: CancelSeek, Run: Run);
        fullPlayer = new(() => Window, workspace, contentSurface, playerArtworkButton, playerArtworkOverlay,
            playerContentFrame, playerVisible, timeline, hoverReveals, covers, smoothScrolls, CreateExpandedQueueRow,
            (row, track) => BindCompactTrackRow(row, track), actions, lifetime.Token);
        var seek = ThinSlider().Background(Color.Transparent).Minimum(0).Maximum(1)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) EndSeekDrag(); });
        return fullPlayer.Build(playerBackdrop, seek, ExpandedTransport, ExpandedHeader, lyricPanel.Build, InitializeCanvas,
            title, artist, currentTime, totalTime);
    }

    private CompactTrackRow CreateExpandedQueueRow()
    {
        CompactTrackRow row = null!;
        row = CreateCompactTrackRow(_ => { if (row.EntryId is { } id) Run(() => PlayQueueEntryAsync(id)); },
            PlayerSecondaryText, queueRow: true);
        trackMenu.Attach(row.Root, () => row.Track, () => row.EntryId);
        return row;
    }

    private Grid ExpandedHeader() =>
        new Grid().Columns("*,Auto").Rows("*").Padding(36, 20).Row(0).Children(
            Icons.LogoView(26, 25).Left().CenterVertical().Column(0),
            ShortcutHint(fullPlayer.ActionButton(Icons.View("x", 24, Color.White), () => fullPlayer.SetOpen(false), 44, coverGlass: false),
                ShortcutAction.Expand, UiText.Get("player.collapse")).Right().Column(1));

    private Grid ExpandedTransport()
    {
        var transport = new Grid().Columns("*").Rows("*");
        transport.Opacity = 0;
        transport.IsHitTestVisible = false;
        transport.Transitions = [Transition.Create(UIElement.OpacityProperty, 220, Easing.CubicBezier(.2, 0, 0, 1))];
        var coverControls = new StackPanel().Horizontal().Spacing(22).CenterHorizontal().CenterVertical().Children(
            ShortcutHint(fullPlayer.IconButton("skip-back-solid", () => Run(() => SkipAsync(-1)), 42), ShortcutAction.Previous),
            ShortcutHint(fullPlayer.ActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("play-solid", 28, Color.White).Center().BindIsVisible(isPlaying, value => !value),
                    Icons.View("pause-solid", 28, Color.White).Center().BindIsVisible(isPlaying)),
                () => Run(ToggleAsync), 60), ShortcutAction.Play),
            ShortcutHint(fullPlayer.IconButton("skip-forward-solid", () => Run(() => SkipAsync(1)), 42), ShortcutAction.Next));
        var like = fullPlayer.ActionButton(new Grid().Columns("*").Rows("*").Children(
                Icons.View("heart", 24, Color.White).Center().BindIsVisible(isLiked, value => !value),
                Icons.View("heart-filled", 24, TrackButtons.OnSelected).Center().BindIsVisible(isLiked)),
            () => Run(ToggleLikeAsync), 38, isLiked).BindIsEnabled(likeAvailable);
        ShortcutHint(like, ShortcutAction.Like);
        void RefreshLikePending() => ((ExpandedGlassButton)like).SetPending(current != null && IsLikePending(current));
        isLiked.Changed += RefreshLikePending;
        likeAvailable.Changed += RefreshLikePending;
        RefreshLikePending();
        var repost = fullPlayer.ActionButton(PlayerRepostGlyph(24, Color.White),
            () => Run(ToggleCurrentTrackRepostAsync), 38, isReposted).BindIsEnabled(repostAvailable);
        ((ExpandedGlassButton)like).Connect(true);
        ((ExpandedGlassButton)repost).Connect(false, TrackButtons.RepostedSurface);
        var share = expandedShareButton = fullPlayer.ActionButton(Icons.View("arrow-square-out", 22, Color.White),
            () => { if (current is { } track) sharing.Open(Pookie.SoundCloud.LibraryItem.FromTrack(track)); }, ExpandedPlayerController.CoverHeaderButtonSize);
        var shuffleControl = fullPlayer.IconButton("shuffle", () => shuffle.Value = !shuffle.Value, 38, shuffle);
        var repeatControl = fullPlayer.ActionButton(RepeatIcon(21), CycleRepeat, 38, repeatActive);
        ShortcutHint(shuffleControl, ShortcutAction.Shuffle);
        ShortcutHint(repeatControl, ShortcutAction.Repeat);
        var playbackTint = Color.FromRgb(28, 76, 76);
        ((ExpandedGlassButton)shuffleControl).Connect(true, playbackTint);
        ((ExpandedGlassButton)repeatControl).Connect(false, playbackTint);
        transport.Children(
            new Border().Background(Color.FromArgb(100, 0, 0, 0)).IsHitTestVisible(false),
            coverControls,
            ExpandedVolumeControl().Left().Top().Margin(ExpandedPlayerController.CoverHeaderInset),
            share.CenterHorizontal().Top().Margin(0, ExpandedPlayerController.CoverHeaderInset),
            ShortcutHint(fullPlayer.IconButton("queue", () => fullPlayer.TogglePanel(PlayerPanel.Queue), ExpandedPlayerController.CoverHeaderButtonSize, fullPlayer.QueueActive), ShortcutAction.Queue)
                .Right().Top().Margin(ExpandedPlayerController.CoverHeaderInset),
            new Grid().Columns("*,*,*").Rows("*").Height(42).Bottom().Margin(16).Children(
                new StackPanel().Horizontal().Spacing(2).Left().Column(0).Children(shuffleControl, repeatControl),
                ShortcutHint(fullPlayer.IconButton("text-align-left", () => fullPlayer.TogglePanel(PlayerPanel.Lyrics), 38, fullPlayer.LyricsActive), ShortcutAction.Lyrics).CenterHorizontal().Column(1),
                new StackPanel().Horizontal().Spacing(2).Right().Column(2).Children(like, repost)));
        return transport;
    }

    private ExpandedGlassSurface ExpandedVolumeControl()
    {
        var slider = ThinSlider().Minimum(0).Maximum(preferences.MaximumVolume).BindValue(volume).CenterVertical();
        var mute = ShortcutHint(fullPlayer.ActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("speaker-high", 20, Color.White).Center().BindIsVisible(muted, value => !value),
                    Icons.View("speaker-slash", 20, Color.White).Center().BindIsVisible(muted)), ToggleMute, ExpandedPlayerController.CoverHeaderButtonSize, paintSurface: false), ShortcutAction.Mute);
        return fullPlayer.BuildVolume(slider, mute);
    }
}
