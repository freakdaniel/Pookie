using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class PlayerPresentation
{

    internal FrameworkElement ExpandedPlayer()
    {
        var actions = new ExpandedPlayerActions(
            HasTrack: () => Ui.PlaybackState.CurrentTrack != null, Generation: () => Ui.PlaybackState.PlayGeneration,
            CanHoldPage: () => !Ui.Track.TrackScrollInMotion() && !Ui.Queue.QueueOpen.Value && !Ui.ShellControls.ProfileOpen.Value,
            DismissTooltips: () => Ui.ShellControls.TooltipLayer.Dismiss(), CloseMenus: () => Ui.Queue.QueueOpen.Value = Ui.ShellControls.ProfileOpen.Value = false,
            ResetCommentPreview: Ui.Track.Details.Comments.ResetPreview, RefreshOverview: Ui.Library.RefreshPendingOverview,
            ActivateLyrics: Ui.PlayerControls.Lyrics.SetActive,
            UpdateCanvas: () => { if (Ui.Canvas.CanvasAmount > 0) Ui.Canvas.SetCanvasAmount(Ui.Canvas.CanvasAmount); },
            RefreshCanvas: Ui.Canvas.RefreshCanvas,
            DetachCanvas: () => { if (Ui.Canvas.DecodingCanvas == null || Ui.Canvas.DecodingCanvas != Ui.Canvas.TrackCanvas) Ui.Canvas.StopCanvasPlayback(); },
            ResumeCanvas: () => { if (Ui.Navigation.CurrentPage.Value == Page.Track) Ui.Canvas.ObserveTrackCanvasViewport(); Ui.Canvas.WakeCanvas?.Invoke(); },
            ResetCanvas: () => Ui.Canvas.StopCanvas(reset: true),
            HasPendingCanvas: () => Ui.Canvas.PlayerCanvas is { Request: not null } or { Bytes: not null },
            CancelSeek: Ui.Playback.CancelSeek, Run: Ui.Runtime.Run);
        Ui.PlayerControls.Expanded = new(() => Ui.Runtime.Window, Ui.Identity.Workspace, Ui.ShellControls.ContentSurface, PlayerArtworkButton, PlayerArtworkOverlay,
            Ui.ShellControls.PlayerContentFrame, Ui.PlayerControls.PlayerVisible, Ui.PlayerControls.Timeline, Ui.PlayerControls.HoverReveals, Ui.Artwork.Covers, Ui.Navigation.SmoothScrolls, CreateExpandedQueueRow,
            (row, track) => Ui.Rows.BindCompactTrackRow(row, track), actions, Ui.Runtime.Lifetime.Token);
        Ui.PlayerControls.Expanded.QueueActive.Changed += () =>
        {
            if (Ui.PlayerControls.Expanded.QueueActive.Value && Ui.Queue.QueuePresentationPending) Ui.Queue.RefreshQueue();
        };
        var seek = ThinSlider().Background(Color.Transparent).Minimum(0).Maximum(1)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) Ui.Playback.BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) Ui.Playback.EndSeekDrag(); });
        return Ui.PlayerControls.Expanded.Build(Ui.PlayerControls.Backdrop, seek, ExpandedTransport, ExpandedHeader, Ui.PlayerControls.Lyrics.Build, Ui.Canvas.InitializeCanvas,
            Ui.PlayerControls.Title, Ui.PlayerControls.Artist, Ui.PlayerControls.CurrentTime, Ui.PlayerControls.TotalTime);
    }

    private CompactTrackRow CreateExpandedQueueRow()
    {
        CompactTrackRow row = null!;
        row = Ui.Rows.CreateCompactTrackRow(_ => { if (row.EntryId is { } id) Ui.Runtime.Run(() => Ui.Queue.PlayQueueEntryAsync(id)); },
            PlayerAppearance.SecondaryText, queueRow: true);
        Ui.RowState.Menu.Attach(row.Root, () => row.Track, () => row.EntryId);
        return row;
    }

    private Grid ExpandedHeader() =>
        new Grid().Columns("*,Auto").Rows("*").Padding(36, 20).Row(0).Children(
            Icons.LogoView(26, 25).Left().CenterVertical().Column(0),
            Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.ActionButton(Icons.View("x", 24, Color.White), () => Ui.PlayerControls.Expanded.SetOpen(false), 44, coverGlass: false),
                ShortcutAction.Expand, UiText.Get("player.collapse")).Right().Column(1));

    private Grid ExpandedTransport()
    {
        var transport = new Grid().Columns("*").Rows("*");
        transport.Opacity = 0;
        transport.IsHitTestVisible = false;
        transport.Transitions = [Transition.Create(UIElement.OpacityProperty, 220, Easing.CubicBezier(.2, 0, 0, 1))];
        var coverControls = new StackPanel().Horizontal().Spacing(22).CenterHorizontal().CenterVertical().Children(
            Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.IconButton("skip-back-solid", () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(-1)), 42), ShortcutAction.Previous),
            Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.ActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("play-solid", 28, Color.White).Center().BindIsVisible(Ui.PlaybackState.IsPlaying, value => !value),
                    Icons.View("pause-solid", 28, Color.White).Center().BindIsVisible(Ui.PlaybackState.IsPlaying)),
                () => Ui.Runtime.Run(Ui.Playback.ToggleAsync), 60), ShortcutAction.Play),
            Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.IconButton("skip-forward-solid", () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(1)), 42), ShortcutAction.Next));
        var like = Ui.PlayerControls.Expanded.ActionButton(new Grid().Columns("*").Rows("*").Children(
                Icons.View("heart", 24, Color.White).Center().BindIsVisible(Ui.Social.IsLiked, value => !value),
                Icons.View("heart-filled", 24, TrackButtons.OnSelected).Center().BindIsVisible(Ui.Social.IsLiked)),
            () => Ui.Runtime.Run(Ui.Social.ToggleLikeAsync), 38, Ui.Social.IsLiked).BindIsEnabled(Ui.Social.LikeAvailable);
        Ui.SettingsView.ShortcutHint(like, ShortcutAction.Like);
        void RefreshLikePending() => ((ExpandedGlassButton)like).SetPending(Ui.PlaybackState.CurrentTrack != null && Ui.Social.IsLikePending(Ui.PlaybackState.CurrentTrack));
        Ui.Social.IsLiked.Changed += RefreshLikePending;
        Ui.Social.LikeAvailable.Changed += RefreshLikePending;
        RefreshLikePending();
        var repost = Ui.PlayerControls.Expanded.ActionButton(Ui.Social.PlayerRepostGlyph(24, Color.White),
            () => Ui.Runtime.Run(Ui.Social.ToggleCurrentTrackRepostAsync), 38, Ui.Social.IsReposted).BindIsEnabled(Ui.Social.RepostAvailable);
        ((ExpandedGlassButton)like).Connect(true);
        ((ExpandedGlassButton)repost).Connect(false, TrackButtons.RepostedSurface);
        var share = Ui.Dialogs.ExpandedShareButton = Ui.PlayerControls.Expanded.ActionButton(Icons.View("arrow-square-out", 22, Color.White),
            () => { if (Ui.PlaybackState.CurrentTrack is { } track) Ui.DialogsView.ShareDialog.Open(Pookie.SoundCloud.LibraryItem.FromTrack(track)); }, ExpandedPlayerController.CoverHeaderButtonSize);
        var shuffleControl = Ui.PlayerControls.Expanded.IconButton("shuffle", () => Ui.Queue.Shuffle.Value = !Ui.Queue.Shuffle.Value, 38, Ui.Queue.Shuffle);
        var repeatControl = Ui.PlayerControls.Expanded.ActionButton(Ui.Queue.RepeatIcon(21), Ui.Queue.CycleRepeat, 38, Ui.Queue.RepeatActive);
        Ui.SettingsView.ShortcutHint(shuffleControl, ShortcutAction.Shuffle);
        Ui.SettingsView.ShortcutHint(repeatControl, ShortcutAction.Repeat);
        var playbackTint = Color.FromRgb(28, 76, 76);
        ((ExpandedGlassButton)shuffleControl).Connect(true, playbackTint);
        ((ExpandedGlassButton)repeatControl).Connect(false, playbackTint);
        transport.Children(
            new Border().Background(Color.FromArgb(100, 0, 0, 0)).IsHitTestVisible(false),
            coverControls,
            ExpandedVolumeControl().Left().Top().Margin(ExpandedPlayerController.CoverHeaderInset),
            share.CenterHorizontal().Top().Margin(0, ExpandedPlayerController.CoverHeaderInset),
            Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.IconButton("queue", () => Ui.PlayerControls.Expanded.TogglePanel(PlayerPanel.Queue), ExpandedPlayerController.CoverHeaderButtonSize, Ui.PlayerControls.Expanded.QueueActive), ShortcutAction.Queue)
                .Right().Top().Margin(ExpandedPlayerController.CoverHeaderInset),
            new Grid().Columns("*,*,*").Rows("*").Height(42).Bottom().Margin(16).Children(
                new StackPanel().Horizontal().Spacing(2).Left().Column(0).Children(shuffleControl, repeatControl),
                Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.IconButton("text-align-left", () => Ui.PlayerControls.Expanded.TogglePanel(PlayerPanel.Lyrics), 38, Ui.PlayerControls.Expanded.LyricsActive), ShortcutAction.Lyrics).CenterHorizontal().Column(1),
                new StackPanel().Horizontal().Spacing(2).Right().Column(2).Children(like, repost)));
        return transport;
    }

    private ExpandedGlassSurface ExpandedVolumeControl()
    {
        var slider = ThinSlider().Minimum(0).Maximum(Ui.Options.Preferences.MaximumVolume).BindValue(Ui.PlayerControls.Volume).CenterVertical();
        var mute = Ui.SettingsView.ShortcutHint(Ui.PlayerControls.Expanded.ActionButton(new Grid().Columns("*").Rows("*").Children(
                    Icons.View("speaker-high", 20, Color.White).Center().BindIsVisible(Ui.PlayerControls.IsMuted, value => !value),
                    Icons.View("speaker-slash", 20, Color.White).Center().BindIsVisible(Ui.PlayerControls.IsMuted)), ToggleMute, ExpandedPlayerController.CoverHeaderButtonSize, paintSurface: false), ShortcutAction.Mute);
        return Ui.PlayerControls.Expanded.BuildVolume(slider, mute);
    }
}
