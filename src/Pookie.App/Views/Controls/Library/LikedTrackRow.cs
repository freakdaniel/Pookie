using Pookie.Localization;
using System.Globalization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Reusable waveform row for tracks, publications and music shared in messages</summary>
internal sealed class LikedTrackRow
{
    /// <summary>Recording currently bound to this reusable control</summary>
    public SoundCloudTrack? Track { get; private set; }
    /// <summary>Container presented by the parent items control</summary>
    public Grid Root { get; }
    /// <summary>Image control displaying the recording's cover</summary>
    public Image Cover { get; } = new Image().Width(TrackRowLayout.CoverSize).Height(TrackRowLayout.CoverSize).StretchMode(Stretch.UniformToFill);
    /// <summary>Label for the recording title</summary>
    public TextBlock Title { get; } = new TextBlock().FontSize(TrackRowLayout.TitleFontSize).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
    /// <summary>Label for the uploader or artist</summary>
    public TextBlock Author { get; } = new TextBlock().FontSize(TrackRowLayout.AuthorFontSize).SemiBold().Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
    /// <summary>Interactive track timeline shown in this row</summary>
    public TrackWaveform Waveform { get; } = new TrackWaveform().Height(TrackRowLayout.WaveformHeight);
    /// <summary>Optional track visual behind the row content</summary>
    public Image TrackArt { get; } = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
    private readonly Border trackArtFrame;
    /// <summary>Backdrop sampled from the track visual</summary>
    public CoverGlassBackdrop TrackArtGlass { get; }
    /// <summary>Button that starts or pauses the bound recording</summary>
    public Button PlayButton { get; }
    internal Image GoPlusBadge { get; } = Icons.GoPlus();
    private readonly Image play = Icons.View("play-solid", 20, TrackButtons.OnSurface).CenterHorizontal().CenterVertical();
    private readonly Image pause = Icons.View("pause-solid", 20, TrackButtons.OnSurface).CenterHorizontal().CenterVertical().IsVisible(false);
    private readonly Image heart = Icons.View("heart", 17, TrackButtons.OnSurface);
    private readonly TextBlock likeCount = new TextBlock().FontSize(13).Bold().CenterVertical();
    private readonly TextBlock playsCount = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).CenterVertical();
    private readonly TextBlock commentsCount = new TextBlock().FontSize(11).Foreground(TextAppearance.Secondary).CenterVertical();
    private readonly StackPanel playsStat;
    private readonly StackPanel commentsStat;
    private readonly Border genreBadge;
    private readonly TextBlock posted = new TextBlock().FontSize(10.5).Foreground(TextAppearance.Secondary).Right();
    private readonly TextBlock genre = new TextBlock().FontSize(10.5).Foreground(TextAppearance.Secondary).Right().TextTrimming(TextTrimming.CharacterEllipsis).MaxWidth(160);
    private readonly TextBlock position = new TextBlock().FontSize(10);
    private readonly TextBlock duration = new TextBlock().FontSize(10);
    private readonly Border positionLabel;
    private readonly Border durationLabel;
    private readonly Button likeButton;
    private readonly Button repostButton;
    private readonly Border artworkFrame;
    private readonly ArtworkHoverZoom artworkZoom;
    private readonly StackPanel metadata;
    private readonly StackPanel actionButtons;
    private readonly Grid actions;
    private readonly Grid details;
    private readonly Grid heading, wave;
    private readonly string actionVariant;
    private readonly bool publication;
    private readonly bool recycleBuffers;
    private double footerReserve;
    private readonly TextBlock collectionTrack = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis).CenterVertical().IsVisible(false);
    private readonly Image repostIcon = Icons.View("repeat", 18, TrackButtons.OnSurface);
    private readonly TextBlock repostCount = new TextBlock().FontSize(13).Bold().CenterVertical();
    private bool snapActionColors = true, embedded;
    /// <summary>Whether scrolling should suspend pointer feedback</summary>
    public bool PauseHoverOnScroll { get; set; }
    /// <summary>True when the pause glyph is displayed instead of the play glyph</summary>
    public bool ShowsPause => pause.IsVisible && !play.IsVisible;

    /// <summary>Creates a reusable track row with playback and library actions</summary>
    /// <param name="select">Handles track selection</param>
    /// <param name="open">Opens the track page</param>
    /// <param name="like">Toggles the track like</param>
    /// <param name="repost">Toggles the track repost</param>
    /// <param name="playlist">Opens the playlist picker</param>
    /// <param name="seek">Requests playback at a waveform position</param>
    /// <param name="artworkLayer">Builds the cover container</param>
    /// <param name="glass">Whether to use glass action buttons</param>
    /// <param name="publication">Whether to use the publication layout</param>
    /// <param name="byline">Optional builder for the artist line</param>
    /// <param name="share">Optional handler for the share action</param>
    /// <param name="recycleBuffers">Whether to retain waveform buffers between bindings</param>
    public LikedTrackRow(Action<SoundCloudTrack> select, Action<SoundCloudTrack> open, Action<SoundCloudTrack> like,
        Action<SoundCloudTrack> repost, Action<SoundCloudTrack> playlist, Action<SoundCloudTrack, double> seek, Func<Image, Grid> artworkLayer, bool glass = false, bool publication = false, Func<TextBlock, FrameworkElement>? byline = null, Action<SoundCloudTrack>? share = null, bool recycleBuffers = false)
    {
        this.publication = publication;
        this.recycleBuffers = recycleBuffers;
        Waveform.RetainRasterOnDetach = recycleBuffers;
        actionVariant = glass ? TrackButtons.Glass : TrackButtons.Tonal;
        likeButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(6).Children(heart.CenterVertical(), likeCount),
            () => { if (Track is { } track) like(track); }, actionVariant, TrackRowLayout.ActionSize);
        repostButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(6).Children(repostIcon.CenterVertical(), repostCount),
            () => { if (Track is { } track) repost(track); }, actionVariant, TrackRowLayout.ActionSize).Hint(UiText.Get("reposts.action.repost"));
        var playlistButton = TrackButtons.Icon(Icons.View("playlist-plus", 18, TrackButtons.OnSurface),
            () => { if (Track is { } track) playlist(track); }, actionVariant, TrackRowLayout.ActionSize).Hint(UiText.Get("playlist.actions.addTrack"));
        playsStat = new StackPanel().Horizontal().Spacing(4).CenterVertical().Children(
            Icons.View("play-solid", 12, TextAppearance.MutedIcon).CenterVertical(), playsCount);
        commentsStat = new StackPanel().Horizontal().Spacing(4).CenterVertical().Children(
            Icons.View("chat-circle", 14, TextAppearance.MutedIcon).CenterVertical(), commentsCount);
        genreBadge = new Border().Background(PopupAppearance.Raised).CornerRadius(9).Padding(8, 2).Right().Child(genre);
        positionLabel = new Border().Background(PopupAppearance.AppBackground).Padding(3, 1).Left().Bottom().Child(position).IsVisible(false);
        durationLabel = new Border().Background(PopupAppearance.AppBackground).Padding(3, 1).Right().Bottom().Child(duration);
        Waveform.SeekRequested += fraction => { if (Track is { } track) seek(track, fraction); };
        artworkZoom = new ArtworkHoverZoom(artworkLayer(Cover));
        artworkFrame = new Border().CornerRadius(TrackRowLayout.CornerRadius).ClipToBounds().Width(TrackRowLayout.CoverSize).Height(TrackRowLayout.CoverSize).Child(artworkZoom);
        metadata = new StackPanel().Vertical().Spacing(3).Right().CenterVertical().Children(posted, genreBadge);
        actionButtons = new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Children(TrackButtons.Connected(likeButton, repostButton),
            TrackButtons.Icon(Icons.View("arrow-square-out", 18), () => { if (Track is { } track) share?.Invoke(track); }, actionVariant, TrackRowLayout.ActionSize).Hint(UiText.Get("common.share")).IsVisible(share != null), playlistButton);
        actions = new Grid().Columns("Auto,*").Rows("*").Children(
            actionButtons.Column(0),
            new StackPanel().Horizontal().Spacing(12).Right().CenterVertical().Column(1).Children(playsStat, commentsStat));
        details = new Grid().Columns("*").Rows("36,56,36").Spacing(16).Padding(TrackRowLayout.ContentInset, TrackRowLayout.VerticalInset);
        var artLayers = new Grid().Columns("*").Rows("*").Children(TrackArt,
            new Border().Background(ArtworkBackdrop.TrackArtScrim).IsHitTestVisible(false));
        trackArtFrame = new Border().CornerRadius(TrackRowLayout.CornerRadius).ClipToBounds()
            .IsHitTestVisible(false).IsVisible(false).Child(artLayers);
        // Only the static artwork and scrim go through this rounded clip.
        // Keep text, buttons and playback progress on the native window.
        if (recycleBuffers && OperatingSystem.IsWindows()) trackArtFrame.CacheMode = new BitmapCache();
        // The window's bitmap cache is not a source for the separate CPU
        // capture. Render the artwork and scrim directly into the glass.
        TrackArtGlass = new(TrackArt, background: trackArtFrame.CacheMode == null ? trackArtFrame : artLayers,
            deferRefraction: recycleBuffers, retainBuffers: recycleBuffers);
        PlayButton = TrackButtons.Icon(new Grid().Columns("*").Rows("*").Children(play, pause),
            () => { if (Track is { } track) select(track); }, TrackButtons.Glass, TrackRowLayout.ActionSize);
        ((MaterialTrackButton)PlayButton).UseCardGlassFallback();
        ((MaterialTrackButton)PlayButton).RetainDecorationOnDetach = recycleBuffers;
        var artworkButton = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0).Column(0).CenterVertical()
            .Content(artworkFrame).OnClick(() => { if (Track is { } track) open(track); });
        heading = new Grid().Columns("36,*,Auto").Rows("*").Spacing(10).Children(
            PlayButton.CenterVertical().Column(0),
            new StackPanel().Vertical().Spacing(3).CenterVertical().Column(1).Children(byline?.Invoke(Author) ?? Author, Icons.WithGoPlus(GoPlusBadge, Title)), metadata.Column(2));
        wave = new Grid().Columns("*").Rows("*")
            .Children(Waveform, positionLabel, durationLabel);
        if (publication) metadata.IsVisible = false;
        Root = new ViewportGrid().Columns($"{TrackRowLayout.CoverSize},*").Rows("*").Spacing(TrackRowLayout.ColumnGap).Height(TrackRowLayout.Height).Children(
            artworkButton, new Grid().Columns("*").Rows("*").Column(1).Children(trackArtFrame,
                details.Children(heading.Row(0), wave.Row(1), new Grid().Columns("*").Rows("*").Row(2).Children(actions, collectionTrack))));
        artworkZoom.Follow(artworkButton);
        VisualTree.Visit(actionButtons, element =>
        {
            if (element is MaterialTrackButton button)
            { button.UseCardGlassFallback(); button.RetainDecorationOnDetach = recycleBuffers; }
        });
        if (publication) Root.SizeChanged += _ =>
        {
            FitPublicationActions();
            // Visibility/width changes during arrange need a fresh measure
            // after that pass, otherwise counters retain their compact bounds.
            Application.Current.Dispatcher?.BeginInvoke(() => Root.InvalidateMeasure());
        };
        ReserveFooter(0);
    }

    /// <summary>Suspends or resumes hover effects during scrolling</summary>
    /// <param name="paused">Whether to suspend hover effects</param>
    public void SetHoverPaused(bool paused)
    {
        artworkZoom.SetHoverPaused(paused);
        Waveform.SetHoverPaused(paused);
    }

    /// <summary>Reuses the supplied highlight raster for row buttons</summary>
    /// <param name="sheen">Shared highlight texture for glass buttons</param>
    public void ShareButtonSheen(SharedGlassSheenRaster sheen)
    {
        ((MaterialTrackButton)PlayButton).SharedSheen = sheen;
        VisualTree.Visit(actionButtons, element =>
        {
            if (element is MaterialTrackButton button) button.SharedSheen = sheen;
        });
    }

    // Embedded rows keep the library's waveform and controls, while allowing
    // their artwork and secondary metadata to fit a narrower conversation.
    /// <summary>Adapts the row to the available embedded width</summary>
    /// <param name="width">Available width in logical units</param>
    public void FitEmbedded(double width)
    {
        embedded = true; positionLabel.Background = durationLabel.Background = Color.Transparent;
        Root.Height = TrackRowLayout.EmbeddedHeight; Waveform.Height = 56;
        if (!details.RowDefinitions[0].Height.Equals(new GridLength(40))) details.RowDefinitions[0].Height = new GridLength(40);
        if (!details.RowDefinitions[1].Height.Equals(new GridLength(56))) details.RowDefinitions[1].Height = new GridLength(56);
        if (!details.RowDefinitions[2].Height.Equals(new GridLength(40))) details.RowDefinitions[2].Height = new GridLength(40);
        details.Spacing = 12; details.Padding = new Thickness(0);
        heading.ColumnDefinitions[0].Width = new GridLength(40);
        Title.FontSize = 15; Author.FontSize = 12;
        PlayButton.Width = PlayButton.Height = 40; PlayButton.CornerRadius = 20;
        VisualTree.Visit(actionButtons, element =>
        {
            if (element is not Button button) return;
            if (button.Width == button.Height) button.Width = 40;
            button.Height = 40; button.CornerRadius = 20;
        });
        ReserveFooter(footerReserve);
        var size = Math.Clamp(width - 360, 72, 160);
        if (Cover.Width != size)
        {
            Cover.Width = Cover.Height = artworkFrame.Width = artworkFrame.Height = size;
            Root.ColumnDefinitions[0].Width = new GridLength(size);
        }
        Root.Spacing = width < 540 ? 12 : 20;
        metadata.IsVisible = false;
        playsStat.IsVisible = commentsStat.IsVisible = false;
        var compact = width - footerReserve < 480;
        // The share panel includes Copy. Keep the primary actions inside a
        // narrow conversation's footer reservation instead of overlapping it.
        likeCount.IsVisible = !compact;
        likeButton.Width = compact ? 40 : double.NaN;
        likeButton.Padding = new Thickness(compact ? 0 : 16, 0);
        TrackButtons.SetCounter(repostButton, repostCount, compact ? "" : Track?.RepostsCount is > 0 ? TrackText.ShortCount(Track.RepostsCount.Value) : "");
        actionButtons.Spacing = compact ? 6 : TrackButtons.ActionSpacing;
    }

    private void FitPublicationActions()
    {
        if (!publication) return;
        var width = Math.Max(0, Root.ActualWidth - TrackRowLayout.CoverSize - TrackRowLayout.ColumnGap - 2 * TrackRowLayout.ContentInset);
        var compact = width < 360;
        likeCount.IsVisible = !compact;
        likeButton.Width = compact ? TrackRowLayout.ActionSize : double.NaN;
        likeButton.Padding = new Thickness(compact ? 0 : 16, 0);
        TrackButtons.SetCounter(repostButton, repostCount, compact ? "" : Track?.RepostsCount is > 0 ? TrackText.ShortCount(Track.RepostsCount.Value) : "");
        playsStat.IsVisible = width >= 480 && Track?.PlaybackCount != null;
        commentsStat.IsVisible = width >= 480 && Track?.CommentCount != null;
    }

    /// <summary>Attaches a command for adding the bound track to the queue</summary>
    /// <param name="enqueue">Adds the bound recording to the queue</param>
    public void AddQueueAction(Action<SoundCloudTrack> enqueue)
    {
        var button = TrackButtons.Icon(Icons.View("queue", 18, TrackButtons.OnSurface),
            () => { if (Track is { } track) enqueue(track); }, actionVariant,
            embedded ? 40 : TrackRowLayout.ActionSize).Hint(UiText.Get("queue.actions.add"));
        ((MaterialTrackButton)button).UseCardGlassFallback();
        ((MaterialTrackButton)button).RetainDecorationOnDetach = recycleBuffers;
        actionButtons.Add(button);
    }

    /// <summary>Reserves horizontal space for the message footer beside the track</summary>
    /// <param name="width">Horizontal space to reserve for the footer</param>
    public void ReserveFooter(double width)
    {
        footerReserve = width;
        actions.Margin = collectionTrack.Margin = new Thickness(0, 0, width, 0);
    }

    /// <summary>Updates the optional collection label accompanying the track</summary>
    /// <param name="text">Optional collection label</param>
    public void SetCollectionContext(string? text)
    { actions.IsVisible = text == null; collectionTrack.IsVisible = text != null; collectionTrack.Text = text ?? ""; }

    /// <summary>Assigns track metadata to this reusable row</summary>
    /// <param name="track">Recording to display in the recycled row</param>
    public void Bind(SoundCloudTrack track)
    {
        var sameTrack = Track != null && Track.Id == track.Id;
        if (!sameTrack || Track?.TrackArtUrl != track.TrackArtUrl) SetTrackArt(null);
        if (!sameTrack || Track?.WaveformUrl != track.WaveformUrl)
        {
            Waveform.SetSamples([]);
            Waveform.IsPlaying = false;
            Waveform.Progress = 0;
        }
        if (!sameTrack)
        {
            ClearActionFocus(); snapActionColors = true;
            TrackButtons.SnapNextChange(likeButton); TrackButtons.SnapNextChange(repostButton);
        }
        Track = track;
        GoPlusBadge.IsVisible = track.IsGoPlus;
        Title.Text = track.Title; Author.Text = track.Author;
        posted.Text = PostedAt(track.CreatedAt);
        genre.Text = track.Genre ?? "";
        likeCount.Text = track.LikesCount is { } likes ? TrackText.ShortCount(likes) : UiText.Get("likes.label");
        TrackButtons.SetCounter(repostButton, repostCount, track.RepostsCount is { } reposts && reposts > 0 ? TrackText.ShortCount(reposts) : "");
        genreBadge.IsVisible = !string.IsNullOrWhiteSpace(track.Genre);
        playsStat.IsVisible = !embedded && track.PlaybackCount != null;
        commentsStat.IsVisible = !embedded && track.CommentCount != null;
        playsCount.Text = TrackText.ShortCount(track.PlaybackCount ?? 0);
        commentsCount.Text = TrackText.ShortCount(track.CommentCount ?? 0);
        duration.Text = TrackText.FormatTime(track.DurationSeconds);
        FitPublicationActions();
    }

    /// <summary>Updates selection, playback and pending like controls together</summary>
    /// <param name="selected">Whether this row represents the current recording</param>
    /// <param name="playing">Whether playback is active</param>
    /// <param name="liked">Whether the current account likes this track</param>
    /// <param name="canLike">Whether the like action is available</param>
    /// <param name="seconds">Playback position in seconds</param>
    /// <param name="pending">Whether the action is awaiting confirmation</param>
    public void Refresh(bool selected, bool playing, bool liked, bool canLike, double seconds, bool pending = false)
    {
        play.IsVisible = !selected || !playing;
        pause.IsVisible = selected && playing;
        TrackButtons.SetGlyph(heart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface, !snapActionColors);
        TrackButtons.SetTextColor(likeCount, liked ? TrackButtons.OnSelected : TrackButtons.OnSurface, !snapActionColors);
        TrackButtons.SetLiked(likeButton, liked, actionVariant);
        PlayButton.Hint(selected && playing ? UiText.Get("playback.pause") : UiText.Get("playback.play"));
        likeButton.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
        TrackButtons.SetAvailability(likeButton, canLike, pending);
        snapActionColors = false;
        Waveform.IsPlaying = selected && playing;
        RefreshPosition(selected, seconds);
    }

    /// <summary>Updates the selected row's position in seconds</summary>
    /// <param name="selected">Whether this row represents the current recording</param>
    /// <param name="seconds">Playback position in seconds</param>
    public void RefreshPosition(bool selected, double seconds)
    {
        positionLabel.IsVisible = selected;
        position.Text = TrackText.FormatTime(selected ? seconds : 0);
        Waveform.Progress = selected && Track is { DurationSeconds: > 0 } track ? seconds / track.DurationSeconds : 0;
    }

    private void ClearActionFocus()
    {
        if (Root.IsFocusWithin && Root.FindVisualRoot() is Window window) window.FocusManager.ClearFocus();
    }

    /// <summary>Updates availability, selection and pending state of the repost action</summary>
    /// <param name="reposted">Whether the current account reposted this track</param>
    /// <param name="available">Whether reposting is available</param>
    /// <param name="pending">Whether the action is awaiting confirmation</param>
    public void RefreshRepost(bool reposted, bool available, bool pending = false)
    {
        TrackButtons.SetReposted(repostButton, reposted, actionVariant);
        TrackButtons.SetGlyph(repostIcon, "repeat", reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface, !snapActionColors);
        TrackButtons.SetTextColor(repostCount, reposted ? TrackButtons.OnReposted : TrackButtons.OnSurface, !snapActionColors);
        TrackButtons.SetAvailability(repostButton, available, pending);
        repostButton.Hint(reposted ? UiText.Get("reposts.actions.undo") : UiText.Get("reposts.action.repost"));
    }

    /// <summary>Replaces or clears the background track visual</summary>
    /// <param name="source">Artwork image, or null to clear it</param>
    public void SetTrackArt(ImageSource? source)
    {
        if (ReferenceEquals(TrackArt.Source, source)) return;
        TrackArt.Source = source; trackArtFrame.IsVisible = source != null;
        Waveform.OnArtwork = source != null;
        if (source == null) TrackArtGlass.Reset();
        else TrackArtGlass.RefreshArtwork();
        ((MaterialTrackButton)PlayButton).AttachGlassBackdrop(source == null ? null : TrackArtGlass);
        VisualTree.Visit(actionButtons, element =>
        {
            if (element is MaterialTrackButton button) button.AttachGlassBackdrop(source == null ? null : TrackArtGlass);
        });
    }

    /// <summary>Prepares the visual backdrop for the visible viewport</summary>
    /// <param name="viewport">Visible area in which to prepare the effect</param>
    /// <returns>True if the visible artwork backdrop was prepared</returns>
    public bool PrepareTrackArtGlass(Rect viewport)
    {
        if (TrackArt.Source == null || !Root.Bounds.IntersectsWith(viewport) || Root.FindVisualRoot() is not Aprillz.MewUI.Window) return false;
        for (Element? element = Root; element != null; element = element.Parent)
            if (element is UIElement { IsVisible: false }) return false;
        TrackArtGlass.RefreshArtwork();
        return TrackArtGlass.Prepare();
    }

    /// <summary>Clears track-specific state before the next binding</summary>
    public void Reset() { ClearActionFocus(); Track = null; GoPlusBadge.IsVisible = false; SetTrackArt(null); Waveform.SetSamples([]); Waveform.IsPlaying = false; Waveform.Progress = 0; positionLabel.IsVisible = false; }

    /// <summary>Releases cached rendering data when the row leaves use</summary>
    public void ReleaseRenderingResources()
    {
        TrackArtGlass.Dispose();
        Waveform.ReleaseRaster();
        VisualTree.Visit(Root, element =>
        {
            if (element is MaterialTrackButton button) button.ReleaseDecorationResources();
        });
    }

    private static string PostedAt(string? value)
    {
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return "";
        var days = Math.Max(0, (DateTimeOffset.UtcNow - date).TotalDays);
        return days switch { < 1 => UiText.Get("time.today"), < 30 => UiText.Format("time.ago.days", (int)days), < 365 => UiText.Format("time.ago.months", (int)(days / 30)), _ => UiText.Format("time.ago.years", (int)(days / 365))};
    }
}
