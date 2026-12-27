using Pookie.Localization;
using System.Globalization;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Owns the active track, its independent section loads and the page controls</summary>
internal sealed partial class TrackDetailController : IDisposable
{
    private readonly TrackPageContext app;
    private readonly TrackPageShell shell;
    private readonly TrackPagePlayback audio;
    private readonly TrackPageSocial social;
    private readonly TrackPageViews views;

    internal TrackDetailController(TrackPageContext app,
        TrackPageShell shell,
        TrackPagePlayback audio,
        TrackPageSocial social,
        TrackPageViews views)
    {
        this.app = app;
        this.shell = shell;
        this.audio = audio;
        this.social = social;
        this.views = views;
        Comments = new(app, audio, shell, new(
            Read: () => State, Publish: value => State = value, IsCurrent: IsCurrent,
            RenderHeader: RenderTrackDetailHeader, WaitForPaint: WaitForTrackResizePaintAsync,
            Scroll: () => Scroll, LoadAvatar: LoadTrackDetailAvatar, OpenLink: OpenSoundCloudPage,
            UserLink: views.UserLink, UpdateProfile: social.UpdateComment));
        resizeCoalescer.Tick += EndTrackResizeCoalescing;
    }

    internal TrackCommentsController Comments { get; }
    internal TrackDetailState? State;
    internal ScrollViewer Scroll = null!;
    internal Image Cover = null!, Backdrop = null!, trackDetailAvatar = null!, PlayIcon = null!, Heart = null!;
    internal Image Hd = null!;
    internal StackPanel HdGroup = null!;
    internal TrackMetadataLine MetadataLine = null!;
    private readonly Image goPlusBadge = Icons.GoPlus();
    private Border Scrim = null!;
    internal TextBlock TitleLabel = null!, Author = null!, Meta = null!, trackDetailStats = null!;
    internal DescriptionTextBlock DescriptionText = null!;
    internal DescriptionLinks DescriptionLinks = null!;
    internal TextBlock trackDetailAuthorName = null!, trackDetailAuthorStats = null!, trackDetailRelatedStatus = null!;
    internal TextBlock LikeCount = null!, PositionLabel = null!, DurationLabel = null!, trackDetailError = null!, trackDetailLicense = null!;
    internal TrackWaveform Waveform = null!;
    private float[]? renderedTrackDetailSamples;
    internal Button PlayButton = null!, LikeButton = null!;
    internal readonly List<CompactTrackRow> RelatedRows = [];
    private bool trackPageWorkQueued;
    private long trackResizeCoalescingStarted;
    internal bool TimelineVisible;

    internal void Restore(TrackDetailState? snapshot, NavigationRoute route)
    {
        State = snapshot?.ForHistory();
        if (route.Page != Page.Track) return;
        Section.Value = route.TrackSection;
        failedTrackSectionCursor = null;
        Render();
    }

    internal Task OpenAsync(SoundCloudTrack track, TrackSection section = TrackSection.Overview, bool reload = false, ChartOrigin? originChart = null)
    {
        if (!reload && app.Page.Value == Page.Track && State?.Track.Id == track.Id)
            return OpenTrackSectionAsync(section);
        return app.Pages.LoadAsync(new NavigationRoute(Page.Track, Track: track, TrackSection: section) { OriginChart = originChart }, async generation =>
        {
            var token = app.Navigation.Token;
            Section.Value = section; failedTrackSectionCursor = null;
            State = new(track, new([], null), new([], null)) { CommentSort = app.Preferences().CommentSort };
            Render();
            if (app.Demo && app.Api.Session == null)
            {
                State = State with { CommentsLoading = false, RelatedLoading = false, SidebarLoading = false, MetadataLoading = false };
                Render(); return;
            }
            app.Run(social.LoadFollowing);
            // These sections are independent: a slow comments response must not hold
            // the title, cover or waveform behind a loading screen.
            await Task.WhenAll(LoadTrackDetailMetadataAsync(track.Id, generation, token),
                Comments.LoadAsync(track.Id, generation, token), LoadTrackDetailRelatedAsync(track.Id, generation, token),
                LoadTrackDetailSidebarAsync(track.Id, generation, token),
                section == TrackSection.Overview ? Task.CompletedTask : LoadTrackSectionAsync(section, generation, token));
        });
    }

    private bool IsCurrent(long id, long generation) => !app.Disposed() && app.Page.Value == Page.Track &&
        generation == app.Navigation.Generation && State?.Track.Id == id;

    private long trackLikeRevision, trackRepostRevision;

    internal void UpdateTrackSocialDetails(long trackId, bool selected, bool repost)
    {
        TrackDetailState Apply(TrackDetailState state)
        {
            long? Count(long? value) => value is { } count ? Math.Max(0, count + (selected ? 1 : -1)) : null;
            if (!repost) return state with { Track = state.Track with { LikesCount = Count(state.Track.LikesCount) } };
            state = state with { Track = state.Track with { RepostsCount = Count(state.Track.RepostsCount) } };
            if (state.Sections.TryGetValue(TrackSection.Reposts, out var list) && app.User() is { } actor)
                state = state with { Sections = new Dictionary<TrackSection, LibraryPage>(state.Sections) {
                    [TrackSection.Reposts] = social.ChangeMembership(list, social.UserItem(actor), selected) } };
            return state;
        }
        foreach (var entry in app.Navigation.History)
            if (entry.Snapshot is { Detail: { } detail } snapshot && detail.Track.Id == trackId)
                entry.Snapshot = snapshot with { Detail = Apply(detail) };
        if (State?.Track.Id != trackId) return;
        if (repost) ++trackRepostRevision; else ++trackLikeRevision;
        State = Apply(State);
        if (app.Page.Value != Page.Track) return;
        RenderTrackDetailHeader();
        if (repost && Section.Value == TrackSection.Reposts) RenderTrackSection();
    }

    internal async Task LoadTrackDetailMetadataAsync(long id, long generation, CancellationToken token)
    {
        var commentsRevision = Comments.CountRevision;
        var likesRevision = trackLikeRevision;
        var repostsRevision = trackRepostRevision;
        try
        {
            // Publish the whole byline once both independent responses are ready.
            // A later quality response must not insert HD into an already visible row.
            var metadata = app.Api.GetTrackAsync(id, token);
            var quality = LoadTrackDetailQualityAsync(id, token);
            await Task.WhenAll(metadata, quality);
            var track = await metadata;
            var upload = await quality;
            await WaitForTrackResizePaintAsync(token);
            if (!IsCurrent(id, generation)) return;
            if (likesRevision != trackLikeRevision) track = track with { LikesCount = State!.Track.LikesCount };
            if (repostsRevision != trackRepostRevision) track = track with { RepostsCount = State!.Track.RepostsCount };
            if (commentsRevision != Comments.CountRevision) track = track with { CommentCount = State!.Track.CommentCount };
            State = State! with { Track = track, Upload = upload, MetadataLoading = false };
            RenderTrackDetailHeader();
            Comments.Render();
            await LoadTrackDetailArtworkAsync(track, generation);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            if (!IsCurrent(id, generation)) return;
            State = State! with { MetadataError = app.Error(error), MetadataLoading = false };
            RenderTrackDetailHeader();
        }
    }

    private async Task<TrackUpload?> LoadTrackDetailQualityAsync(long id, CancellationToken token)
    {
        try
        {
            return await app.Api.GetTrackUploadAsync(id, token);
        }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            // Quality is optional metadata. Unknown uploads have no badge.
            Pookie.Logging.AppLog.Failure("Pookie.Track", "Не удалось получить формат исходного файла", error, Serilog.Events.LogEventLevel.Debug);
            return null;
        }
    }

    internal void RenderTrackDetailQuality()
    {
        var upload = State?.Upload;
        var visible = State is { MetadataLoading: false } && upload?.IsLossless == true;
        HdGroup.IsVisible = Hd.IsVisible = visible;
        if (!visible || upload == null) { Hd.Hint(null); return; }
        var codec = upload.Codec!.Trim().ToUpperInvariant();
        if (codec.StartsWith("PCM_", StringComparison.Ordinal) && codec.Length > 5 && "SUF".Contains(codec[4]))
        {
            var bits = new string(codec.Skip(5).TakeWhile(char.IsAsciiDigit).ToArray());
            if (bits.Length > 0) codec = UiText.Format("audio.format.pcm", bits);
        }
        var details = new List<string> { codec };
        if (upload.SampleRate is > 0) details.Add(UiText.Compose($"{(upload.SampleRate.Value / 1000d).ToString("0.###", CultureInfo.CurrentCulture)}{UiText.Get("audio.sampleRate.unit")}"));
        if (upload.Channels is > 0) details.Add(upload.Channels == 1 ? UiText.Get("audio.channels.mono") : upload.Channels == 2 ? UiText.Get("audio.channels.stereo") : UiText.Format("audio.format.channels", upload.Channels));
        Hd.Hint(UiText.Compose($"{UiText.Get("track.audio.losslessUpload")}{UiText.Join(" · ", details)}"));
    }

    private async Task LoadTrackDetailRelatedAsync(long id, long generation, CancellationToken token)
    {
        try
        {
            var result = await app.Api.GetRelatedTracksAsync(id, token);
            await WaitForTrackResizePaintAsync(token);
            if (!IsCurrent(id, generation)) return;
            State = State! with { Related = result, RelatedLoading = false };
            RenderTrackDetailRelated();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            if (!IsCurrent(id, generation)) return;
            State = State! with { RelatedLoading = false, RelatedError = app.Error(error) };
            RenderTrackDetailRelated();
        }
    }

    internal async Task LoadTrackDetailArtworkAsync(SoundCloudTrack track, long generation)
    {
        var sourceTask = app.Artwork.GetLibraryArtworkAsync(track);
        var backdropTask = LoadTrackDetailBackdropAsync(track, generation, sourceTask);
        var samplesTask = audio.WaveformAsync(track);
        var avatarTask = app.Artwork.SharedArtworkAsync(track.User?.AvatarUrl);
        try
        {
            var source = await sourceTask;
            if (!IsTrackDetailArtworkCurrent(track, generation)) return;
            app.Covers.SetCardArtwork(Cover, source, track.ArtworkUrl ?? track.User?.AvatarUrl, finished: true);
            var samples = await samplesTask;
            if (!IsTrackDetailArtworkCurrent(track, generation)) return;
            if (samples != null && State!.Track.WaveformUrl == track.WaveformUrl && !ReferenceEquals(renderedTrackDetailSamples, samples))
            { renderedTrackDetailSamples = samples; Waveform.SetSamples(samples); }
            var avatar = await avatarTask;
            if (IsTrackDetailArtworkCurrent(track, generation)) trackDetailAvatar.Source = avatar != null ? avatar : Icons.Source("user");
        }
        finally { await backdropTask; }
    }

    internal void Render()
    {
        if (State == null) return;
        renderedTrackDetailSamples = null; Waveform.SetSamples([]); Backdrop.Source = null;
        Scrim.Background = ArtworkBackdrop.CardScrim;
        Waveform.OnArtwork = false;
        Glass?.RefreshArtwork();
        var track = State.Track;
        app.Covers.SetCardArtwork(Cover, app.Artwork.LibraryCoverCache.GetValueOrDefault(track.Id), track.ArtworkUrl ?? track.User?.AvatarUrl);
        trackDetailAvatar.Source = Icons.Source("user");
        RenderTrackDetailHeader(); Comments.Render(); RenderTrackDetailRelated(); RenderTrackDetailSidebar(); RenderTrackSection();
        app.Run(() => LoadTrackDetailArtworkAsync(track, app.Navigation.Generation));
    }

    internal void RenderTrackDetailHeader()
    {
        if (State is not { } state) return;
        var track = state.Track;
        // A late primary metadata response may still contain the preview length
        // after playback has resolved the full track through a regional source.
        if (audio.Ready() && audio.Current() is { } playing && playing.Id == track.Id && playing.DurationSeconds > track.DurationSeconds)
        {
            track = track with { Duration = playing.Duration, FullDuration = playing.FullDuration };
            State = state = state with { Track = track };
        }
        audio.RefreshCanvas();
        Comments.RefreshComposer();
        goPlusBadge.IsVisible = track.IsGoPlus;
        PlayButton.IsEnabled = !track.IsGoPlus || app.User()?.HasGoPlus == true;
        TitleLabel.Text = track.Title; Author.Text = trackDetailAuthorName.Text = track.Author;
        Meta.Text = UiText.Compose($"· {UiText.Join(" · ", new[] { track.Genre, TrackText.DetailAge(track.CreatedAt) }.Where(value => !string.IsNullOrWhiteSpace(value)))}");
        RenderTrackDetailQuality();
        MetadataLine.SetMetadataReady(track.Id, !state.MetadataLoading);
        trackDetailStats.Text = DetailCompactCount(track.PlaybackCount);
        trackDetailSidebarLikes.Text = DetailCompactCount(track.LikesCount);
        SidebarReposts.Text = DetailCompactCount(track.RepostsCount);
        DescriptionText.Text = track.Description ?? "";
        DescriptionText.IsVisible = !string.IsNullOrWhiteSpace(track.Description);
        trackDetailLicense.Text = TrackLicense(track.License);
        trackDetailLicense.IsVisible = trackDetailLicense.Text.Length > 0;
        trackDetailAuthorStats.Text = string.Join("  ·  ", new[] {
            track.User?.FollowersCount is { } followers ? UiText.FollowerCount(followers) : null,
            track.User?.TrackCount is { } trackCount ? UiText.TrackCount(trackCount) : null }.Where(value => value != null));
        DurationLabel.Text = TrackText.FormatTime(track.DurationSeconds);
        trackDetailError.Text = state.MetadataError;
        trackDetailError.IsVisible = state.MetadataError.Length > 0;
        RefreshPlayback(); social.RefreshFollowing();
    }

    internal void RefreshPlayback()
    {
        if (app.Page.Value != Page.Track || State is not { } state) return;
        var track = state.Track; var selected = track.Id == audio.Current()?.Id;
        PlayIcon.Source = Icons.Source(selected && audio.Playing.Value ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
        PlayButton.Hint(selected && audio.Playing.Value ? UiText.Get("playback.pause") : UiText.Get("playback.play"));
        Waveform.IsPlaying = selected && audio.Playing.Value;
        RefreshPosition();
        var liked = social.Liked(track);
        TrackButtons.SetGlyph(Heart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(LikeCount, liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetLiked(LikeButton, liked, TrackButtons.Glass);
        social.RefreshRepost();
        LikeButton.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
        LikeCount.Text = TrackText.DetailCount(track.LikesCount);
        TrackButtons.SetAvailability(LikeButton, social.CanLike(track), social.Pending(track));
    }

    internal void RefreshPosition()
    {
        if (app.Page.Value != Page.Track || State is not { } state) return;
        if (!TrackTimelineInViewport())
        {
            TimelineVisible = false;
            Comments.AdvancePreview(0, false);
            return;
        }
        var selected = state.Track.Id == audio.Current()?.Id;
        Waveform.Progress = selected && state.Track.DurationSeconds > 0 ? audio.Position() / state.Track.DurationSeconds : 0;
        PositionLabel.Text = TrackText.FormatTime(selected ? audio.Position() : 0);
        var playing = selected && audio.Playing.Value && !audio.Player().IsOpen && shell.Window().IsActive && shell.Window().WindowState != WindowState.Minimized;
        var previewingSeek = audio.PreviewingSeek();
        Comments.AdvancePreview(selected ? audio.Position() : 0, playing && !previewingSeek);
    }

    internal bool TrackTimelineInViewport() => app.Page.Value == Page.Track && shell.Workspace().IsVisible &&
        Waveform.Bounds.IntersectsWith(Scroll.Bounds.Intersect(shell.Scroll().Bounds));

    internal void RefreshTrackTimelineViewport()
    {
        var visible = TrackTimelineInViewport();
        if (visible == TimelineVisible) return;
        TimelineVisible = visible;
        // Hidden text changes dirty the hero's layout. Retain playback position
        // in the model and catch up when scrolling reveals the hero again.
        RefreshPosition();
    }

    private void RenderTrackDetailRelated()
    {
        if (State is not { } state) return;
        var related = state.Related.Tracks.Where(track => track.Id != state.Track.Id).Take(6).ToArray();
        for (var i = 0; i < RelatedRows.Count; i++)
        {
            var row = RelatedRows[i]; row.Root.IsVisible = i < related.Length;
            views.BindCompact(row, i < related.Length ? related[i] : null);
        }
        trackDetailRelatedStatus.Text = state.RelatedLoading ? UiText.Get("track.related.loading") : state.RelatedError.Length > 0 ? state.RelatedError : related.Length == 0 ? UiText.Get("track.related.empty") : "";
        trackDetailRelatedStatus.IsVisible = trackDetailRelatedStatus.Text.Length > 0;
    }

    private static string DetailCompactCount(long? count) => count switch
    {
        >= 1_000_000 => (count.Value / 1_000_000d).ToString("0.##", CultureInfo.CurrentCulture) + "M",
        >= 10_000 => (count.Value / 1_000d).ToString("0.#", CultureInfo.CurrentCulture) + "K",
        _ => TrackText.DetailCount(count)
    };

    private static string TrackLicense(string? license) => license switch
    {
        "all-rights-reserved" => "",
        "cc-by" => "Creative Commons · Attribution",
        "cc-by-sa" => "Creative Commons · Attribution — ShareAlike",
        "cc-by-nd" => "Creative Commons · Attribution — NoDerivatives",
        "cc-by-nc" => "Creative Commons · Attribution — NonCommercial",
        "cc-by-nc-sa" => "Creative Commons · Attribution — NonCommercial — ShareAlike",
        "cc-by-nc-nd" => "Creative Commons · Attribution — NonCommercial — NoDerivatives",
        "cc0" => "Creative Commons · Public Domain",
        _ => ""
    };

    /// <summary>Releases the page's pooled rows, artwork and UI timers on the window thread</summary>
    public void Dispose()
    {
        DisposeTrackSectionViews();
        Glass?.Dispose();
        app.Page.Changed -= OnPageChanged;
        Comments.Dispose();
        DescriptionLinks.Dispose();
        resizeCoalescer.Dispose();
    }

    internal void OpenSoundCloudPage(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Host is not ("soundcloud.com" or "www.soundcloud.com") || uri.UserInfo != "") return;
        shell.External(uri.AbsoluteUri, () => app.Status.Value = UiText.Get("links.soundcloud.openFailed"));
    }

    private void LoadTrackDetailAvatar(Image image, string? url, long trackId, Action? ready = null)
    {
        var generation = app.Navigation.Generation;
        app.Run(async () =>
        {
            var source = await app.Artwork.TrackAvatarAsync(url);
            if (!IsCurrent(trackId, generation)) return;
            if (source != null) image.Source = source;
            ready?.Invoke();
        });
    }
}
