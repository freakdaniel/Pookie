using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class PlayerPresentation
{
    internal StackPanel PlayerTrackInfo { get; private set; } = null!;

    internal TextBlock PlayerTrackTitle { get; private set; } = null!;
    internal TextBlock PlayerTrackArtist { get; private set; } = null!;
    internal Button PlayerRepostButton { get; private set; } = null!;

    internal Border PlayerArtworkOverlay { get; private set; } = null!;

    internal Button PlayerArtworkButton { get; private set; } = null!;

    internal DispatcherTimer? HiddenPlayerWarmup { get; private set; }

    internal void ScheduleHiddenPlayerWarmup()
    {
        if (Ui.Runtime.IsDisposed || Ui.PlayerControls.PlayerVisible.Value && Ui.PlayerControls.Expanded.LayoutPrepared) return;
        if (HiddenPlayerWarmup == null)
        {
            HiddenPlayerWarmup = new(TimeSpan.FromMilliseconds(150));
            HiddenPlayerWarmup.Tick += PrepareHiddenPlayerBackdrop;
        }
        HiddenPlayerWarmup.Stop();
        HiddenPlayerWarmup.Start();
    }

    internal void PrepareHiddenPlayerBackdrop()
    {
        HiddenPlayerWarmup?.Stop();
        if (Ui.Runtime.IsDisposed || Ui.Runtime.Window.ClientSize.Width <= 0 || Ui.Runtime.Window.ClientSize.Height < PlayerAppearance.BarHeight) return;
        Ui.PlayerControls.Expanded.WarmUp(Ui.GetDisplayMetrics().RenderScale);
        if (Ui.PlayerControls.PlayerVisible.Value) return;
        Ui.PlayerControls.Lyrics.PrepareViewport();
        var display = Ui.GetDisplayMetrics();
        var viewport = display.ClientDip;
        var scale = display.RenderScale;
        var graphics = Ui.Runtime.Window.GraphicsFactory;
        if (!Ui.PlayerControls.Backdrop.PrepareRaster(graphics, display.RenderWidth)) return;

        // Warm the player gradient's image brush and transport glyphs in a
        // temporary surface. The first Play can then paint its own live layer.
        var bounds = new Rect(0, viewport.Height - PlayerAppearance.BarHeight, viewport.Width, PlayerAppearance.BarHeight);
        var width = Math.Min(1440, bounds.Width);
        Ui.ShellControls.PlayerContentFrame.Measure(new Size(width, bounds.Height));
        Ui.ShellControls.PlayerContentFrame.Arrange(new Rect((bounds.Width - width) / 2, bounds.Y, width, bounds.Height));
        using var snapshot = new DialogSnapshot(graphics, bounds, scale);
        snapshot.Capture(context =>
        {
            Ui.PlayerControls.Backdrop.RenderRegion(context, bounds, bounds, 1);
            Ui.ShellControls.PlayerContentFrame.Render(context);
        }, Color.Transparent);
    }

    internal void ShowCompactPlayerBar()
    {
        if (Ui.PlayerControls.PlayerVisible.Value) return;
        if (!OperatingSystem.IsLinux() || !Ui.CollectionView.LibraryHoverSuspended || !Ui.Track.TrackScrollInMotion())
        {
            Ui.PlayerControls.PlayerVisible.Value = true;
            return;
        }

        // Reserve the new viewport height once if playback opens during a
        // scroll. Resizing the entire scrolling page on every reveal frame
        // competes with already-delivered wheel input.
        var chrome = Ui.ShellControls.PlayerChrome.Transitions;
        var backdrop = Ui.PlayerControls.Backdrop.Transitions;
        Ui.ShellControls.PlayerChrome.Transitions = Ui.PlayerControls.Backdrop.Transitions = null;
        try { Ui.PlayerControls.PlayerVisible.Value = true; }
        finally { Ui.ShellControls.PlayerChrome.Transitions = chrome; Ui.PlayerControls.Backdrop.Transitions = backdrop; }
    }

    internal void RefreshPlayerTimeline()
    {
        Ui.PlayerControls.Timeline.ShowLoading(Ui.PlaybackState.Loading.Value && !Ui.PlaybackState.AudioReady);
        Ui.PlayerControls.Expanded?.SyncTimeline();
    }

    internal FrameworkElement PlayerBar()
    {
        Ui.PlaybackState.Loading.Changed += RefreshPlayerTimeline;
        RefreshPlayerTimeline();
        var idleHeart = Icons.View("heart", 19, Color.White);
        var likedHeart = Icons.View("heart-filled", 19, PlayerAppearance.LikedHeart);
        var hoverHeart = Icons.View("heart-filled", 19, Color.FromRgb(255, 255, 255));
        likedHeart.Opacity = 0;
        hoverHeart.Opacity = 0;
        foreach (var heart in new[] { idleHeart, likedHeart, hoverHeart })
            heart.Transitions = [Transition.Create(UIElement.OpacityProperty, 190, Easing.CubicBezier(0.2, 0, 0, 1))];
        bool heartHovered = false;
        void RefreshHeart()
        {
            idleHeart.Opacity = !heartHovered && !Ui.Social.IsLiked.Value ? PlayerAppearance.IdleIconOpacity : 0;
            likedHeart.Opacity = Ui.Social.IsLiked.Value ? 1 : 0;
            hoverHeart.Opacity = heartHovered && !Ui.Social.IsLiked.Value ? 1 : 0;
        }
        Ui.Social.IsLiked.Changed += RefreshHeart;
        var heartButton = new Button().Background(Color.Transparent).BorderBrush(Color.Transparent).BorderThickness(0)
            .Padding(0).Width(30).Height(30).CornerRadius(15).Content(new Grid().Columns("*").Rows("*").Children(
                idleHeart.CenterHorizontal().CenterVertical(),
                likedHeart.CenterHorizontal().CenterVertical(),
                hoverHeart.CenterHorizontal().CenterVertical()))
            .BindIsEnabled(Ui.Social.LikeAvailable)
            .OnMouseEnter(_ => { heartHovered = true; RefreshHeart(); })
            .OnMouseLeave(_ => { heartHovered = false; RefreshHeart(); })
            .OnClick(() => Ui.Runtime.Run(Ui.Social.ToggleLikeAsync));
        RefreshHeart();
        Ui.SettingsView.ShortcutHint(heartButton, ShortcutAction.Like);
        PlayerRepostButton = PlayerAppearance.CreateButton(Ui.Social.PlayerRepostGlyph(19, Color.White),
            () => Ui.Runtime.Run(Ui.Social.ToggleCurrentTrackRepostAsync), Ui.Social.IsReposted).BindIsEnabled(Ui.Social.RepostAvailable);
        void RefreshRepostHint() => PlayerRepostButton.Hint(Ui.Social.IsReposted.Value ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
        Ui.Social.IsReposted.Changed += RefreshRepostHint;
        RefreshRepostHint();
        var share = Ui.Dialogs.PlayerShareButton = PlayerAppearance.CreateButton(Icons.View("arrow-square-out", 19, Color.White),
            () => { if (Ui.PlaybackState.CurrentTrack is { } track) Ui.DialogsView.ShareDialog.Open(Pookie.SoundCloud.LibraryItem.FromTrack(track)); }).BindIsEnabled(Ui.PlayerControls.PlayerVisible).Hint(UiText.Get("common.share"));

        Ui.PlayerControls.OutgoingMiniCover = new Border().Child(Ui.PlayerControls.OutgoingMiniArtwork);
        Ui.PlayerControls.MiniArtworkFade.TransitionCompleted += () =>
        {
            Ui.PlayerControls.OutgoingMiniArtwork.Source = null;
            if (Ui.PlayerControls.QueuedMiniArtwork is { } next && next.Generation == Ui.PlaybackState.PlayGeneration && !Ui.Runtime.IsDisposed)
                Ui.Artwork.SetMiniArtwork(next.Source, next.Generation);
            else Ui.PlayerControls.QueuedMiniArtwork = null;
        };
        PlayerArtworkOverlay = new Border().Background(Color.FromArgb(140, 0, 0, 0))
            .Child(Icons.View("arrows-out", 23, Color.White).Center());
        PlayerArtworkOverlay.Opacity = 0;
        PlayerArtworkOverlay.Transitions = [Transition.Create(UIElement.OpacityProperty, 180, Easing.CubicBezier(.2, 0, 0, 1))];
        PlayerArtworkButton = new Button().Background(Color.FromRgb(59, 59, 59)).BorderThickness(0).Padding(0)
            .CornerRadius(6).Width(48).Height(48)
            .Content(new Border().CornerRadius(6).ClipToBounds()
                .Child(new Grid().Columns("*").Rows("*").Children(Ui.PlayerControls.Artwork, Ui.PlayerControls.MiniArtworkFade, PlayerArtworkOverlay)))
            .Hint(UiText.Get("player.expand"))
            .OnMouseEnter(_ => PlayerArtworkOverlay.Opacity = 1)
            .OnMouseLeave(_ => PlayerArtworkOverlay.Opacity = 0)
            .OnGotFocus(() => PlayerArtworkOverlay.Opacity = KeyboardFocusFeedback.IsVisible(PlayerArtworkButton) || PlayerArtworkButton.IsMouseOver ? 1 : 0)
            .OnLostFocus(() => PlayerArtworkOverlay.Opacity = 0)
            .OnClick(() => Ui.PlayerControls.Expanded.SetOpen(true));

        PlayerTrackTitle = new CommentTextBlock().BindText(Ui.PlayerControls.Title).FontSize(13).Bold().Foreground(TrackButtons.OnSurface)
            .Height(18).TextTrimming(TextTrimming.CharacterEllipsis);
        PlayerTrackArtist = new CommentTextBlock().BindText(Ui.PlayerControls.Artist).FontSize(11).Foreground(PlayerAppearance.SecondaryText)
            .Height(16).TextTrimming(TextTrimming.CharacterEllipsis);
        Ui.Track.AttachTrackTitle(PlayerTrackTitle, () => Ui.PlaybackState.CurrentTrack);
        Ui.Profiles.AttachUserLink(PlayerTrackArtist, () => Ui.PlaybackState.CurrentTrack?.User);
        PlayerTrackInfo = new StackPanel().Vertical().Spacing(4).MaxWidth(180).Margin(4, 0, 0, 0).CenterVertical()
            .Children(PlayerTrackTitle, PlayerTrackArtist);
        Ui.PlayerControls.VolumeSlider = ThinSlider().Minimum(0).Maximum(Ui.Options.Preferences.MaximumVolume).BindValue(Ui.PlayerControls.Volume).Width(72).CenterVertical()
            .OnValueChanged(value => { Ui.PlayerControls.IsMuted.Value = value == 0; Ui.Runtime.RunSync(Ui.Playback.ApplyMusicVolume); });
        const double playButtonSize = 34, playGlyphSize = 19;
        Ui.PlayerControls.PlayerPlayButton = new ExpandedGlassButton(null, playerBackdrop: Ui.PlayerControls.Backdrop)
            .Initialize(new Grid().Width(playButtonSize).Height(playButtonSize).Columns("*").Rows("*").Children(
                Icons.View("play-solid", playGlyphSize, TrackButtons.OnSurface).Center().BindIsVisible(Ui.PlaybackState.IsPlaying, value => !value),
                Icons.View("pause-solid", playGlyphSize, TrackButtons.OnSurface).Center().BindIsVisible(Ui.PlaybackState.IsPlaying)))
            .Width(playButtonSize).Height(playButtonSize).CornerRadius(playButtonSize / 2).OnClick(() => Ui.Runtime.Run(Ui.Playback.ToggleAsync));
        Ui.SettingsView.ShortcutHint(Ui.PlayerControls.PlayerPlayButton, ShortcutAction.Play);
        Ui.ShellControls.PlayerContentFrame = new Border().Height(PlayerAppearance.BarHeight)
            .Padding(36, 8).Bottom().Child(new Grid().Columns($"*,{PlayerBarViewport.ControlsWidth},*").Rows("*").Spacing(12).Children(
            new Grid().Columns("48,Auto,Auto,Auto,Auto").Rows("*").Spacing(6).Left().CenterVertical().Column(0).Children(
                PlayerArtworkButton.Column(0),
                PlayerTrackInfo.Column(1),
                heartButton.CenterVertical().Column(2), PlayerRepostButton.Column(3), share.Column(4)),
            new Grid().Columns("*").Rows("34,18").Spacing(4).CenterVertical().Column(1).Children(
                new StackPanel().Horizontal().Spacing(10).CenterHorizontal().Row(0).Children(
                    Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(Icons.View("skip-back-solid", 18, Color.White), () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(-1))), ShortcutAction.Previous).CenterVertical(),
                    Ui.PlayerControls.PlayerPlayButton,
                    Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(Icons.View("skip-forward-solid", 18, Color.White), () => Ui.Runtime.Run(() => Ui.Queue.SkipAsync(1))), ShortcutAction.Next).CenterVertical()),
                Ui.PlayerControls.Timeline.Root.Row(1)),
            new StackPanel().Horizontal().Spacing(12).CenterVertical().Right().Column(2).Children(
                Ui.ShellControls.QueueButton = Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(Icons.View("queue", 19, Color.White), Ui.ToggleCompactQueue, Ui.Queue.QueueOpen), ShortcutAction.Queue),
                Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(Icons.View("shuffle", 19, Color.White), () => Ui.Queue.Shuffle.Value = !Ui.Queue.Shuffle.Value, Ui.Queue.Shuffle), ShortcutAction.Shuffle),
                Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(Ui.Queue.RepeatIcon(19), Ui.Queue.CycleRepeat, Ui.Queue.RepeatActive), ShortcutAction.Repeat),
                new StackPanel().Horizontal().Spacing(4).CenterVertical().Children(
                    Ui.SettingsView.ShortcutHint(PlayerAppearance.CreateButton(new Grid().Columns("*").Rows("*").Children(
                        Icons.View("speaker-high", 19, Color.White).CenterHorizontal().CenterVertical().BindIsVisible(Ui.PlayerControls.IsMuted, value => !value),
                        Icons.View("speaker-slash", 19, Color.White).CenterHorizontal().CenterVertical().BindIsVisible(Ui.PlayerControls.IsMuted)), ToggleMute), ShortcutAction.Mute),
                    Ui.PlayerControls.VolumeSlider))));
        // The backdrop is shared with the rounded content corners above the player.
        Ui.PlayerControls.Backdrop.Height(0).Bottom().BindIsVisible(Ui.PlayerControls.PlayerVisible);
        Ui.PlayerControls.Backdrop.Opacity = 0;
        Ui.PlayerControls.Backdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 250, Easing.CubicBezier(0.2, 0, 0, 1))];
        Ui.PlayerControls.Backdrop.Bind(UIElement.OpacityProperty, Ui.PlayerControls.PlayerVisible, visible => visible ? 1d : 0d);
        Ui.ShellControls.PlayerChrome = new Border().Background(Color.Transparent).BorderThickness(0).ClipToBounds()
            .Child(new PlayerBarViewport(Ui.ShellControls.PlayerContentFrame, PlayerTrackInfo));
        Ui.ShellControls.PlayerChrome.Opacity = 0;
        Ui.ShellControls.PlayerChrome.Height = 0;
        Ui.ShellControls.PlayerChrome.Transitions = [
            Transition.Create(UIElement.OpacityProperty, 250, Easing.CubicBezier(0.2, 0, 0, 1)),
            Transition.Create(FrameworkElement.HeightProperty, 420, Easing.CubicBezier(0.16, 1, 0.3, 1))];
        Ui.ShellControls.PlayerChrome.BindIsVisible(Ui.PlayerControls.PlayerVisible);
        Ui.ShellControls.PlayerChrome.Bind(UIElement.OpacityProperty, Ui.PlayerControls.PlayerVisible, visible => visible ? 1d : 0d);
        Ui.ShellControls.PlayerChrome.Bind(FrameworkElement.HeightProperty, Ui.PlayerControls.PlayerVisible, visible => visible ? PlayerAppearance.BarHeight : 0d);
        return Ui.ShellControls.PlayerChrome;
    }

    internal Slider ThinSlider()
    {
        var slider = new Slider().Height(12).BorderThickness(0).BorderBrush(Color.Transparent)
            .Background(LoadingTrack.RailColor).ThumbBrush(Color.FromArgb(0, 208, 208, 208)).ThumbBorderBrush(Color.Transparent);
        slider.Transitions = [Transition.Create(Slider.ThumbBrushProperty, 180, Easing.CubicBezier(.2, 0, 0, 1))];
        Ui.PlayerControls.HoverReveals.Add(new HoverReveal(slider, visible =>
            slider.ThumbBrush = Color.FromArgb((byte)(visible ? 255 : 0), 208, 208, 208)));
        return slider;
    }
}
