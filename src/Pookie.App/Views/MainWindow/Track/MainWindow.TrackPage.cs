using Pookie.Localization;
using System.Globalization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private sealed record TrackDetailState(SoundCloudTrack Track, TrackCommentPage Comments, TrackPage Related,
        bool CommentsLoading = true, bool RelatedLoading = true, string CommentsError = "", string RelatedError = "", string MetadataError = "")
    {
        /// <summary>Loaded fan and collection previews, if available.</summary>
        public TrackSidebar? Sidebar { get; init; }
        /// <summary>Whether sidebar data is still pending.</summary>
        public bool SidebarLoading { get; init; } = true;
        /// <summary>Whether supplementary track metadata is still pending.</summary>
        public bool MetadataLoading { get; init; } = true;
        /// <summary>Properties of the original upload when available.</summary>
        public TrackUpload? Upload { get; init; }
        /// <summary>Loaded result pages keyed by detail section.</summary>
        public IReadOnlyDictionary<TrackSection, LibraryPage> Sections { get; init; } = new Dictionary<TrackSection, LibraryPage>();
        /// <summary>Whether the active section is fetching results.</summary>
        public bool SectionLoading { get; init; }
        /// <summary>Error text for the current section, or an empty string.</summary>
        public string SectionError { get; init; } = "";
        /// <summary>Selected server order for top-level comments.</summary>
        public string CommentSort { get; init; } = "NEWEST";
        /// <summary>Unsent text retained while viewing this track.</summary>
        public string CommentDraft { get; init; } = "";
        /// <summary>Optional track offset in milliseconds captured for the current draft.</summary>
        public double? CommentTimestamp { get; init; }
    }
    private TrackDetailState? trackDetailState;
    private ScrollViewer trackDetailScroll = null!;
    private Image trackDetailCover = null!, trackDetailBackdrop = null!, trackDetailAvatar = null!, trackDetailPlayIcon = null!, trackDetailHeart = null!;
    private Image trackDetailHd = null!;
    private StackPanel trackDetailHdGroup = null!;
    private TrackMetadataLine trackDetailMetadataLine = null!;
    private Border trackDetailScrim = null!;
    private TextBlock trackDetailTitle = null!, trackDetailAuthor = null!, trackDetailMeta = null!, trackDetailStats = null!;
    private DescriptionTextBlock trackDetailDescription = null!;
    private DescriptionLinks trackDescriptionLinks = null!;
    private TextBlock trackDetailAuthorName = null!, trackDetailAuthorStats = null!, trackDetailCommentsTitle = null!, trackDetailCommentsStatus = null!, trackDetailRelatedStatus = null!;
    private TextBlock trackDetailLikeCount = null!, trackDetailPosition = null!, trackDetailDuration = null!, trackDetailError = null!, trackDetailLicense = null!;
    private TrackWaveform trackDetailWaveform = null!;
    private float[]? renderedTrackDetailSamples;
    private StackPanel trackDetailComments = null!;
    private LibraryLoadingView trackCommentsLoadingView = null!;
    private Button trackDetailPlay = null!, trackDetailLike = null!, trackDetailMoreComments = null!;
    private readonly List<CompactTrackRow> trackDetailRelatedRows = [];
    private long renderedCommentsTrack;
    private double renderedCommentsDuration;
    private long renderedCommentsViewer;
    private SoundCloudComment[] renderedComments = [];
    private int renderedCommentCount;
    private SoundCloudComment[]? stagedCommentRows;
    private TaskCompletionSource? stagedCommentsReady;
    private bool trackPageWorkQueued;
    private long trackResizeCoalescingStarted;
    private bool trackTimelineVisible;

    private Task OpenTrackFromRowAsync(SoundCloudTrack track, FrameworkElement source)
    {
        ChartOrigin? origin = null;
        if (page.Value == Page.Home && homeChartDetail is { } chart && homeChart.IsAncestorOf(source))
            origin = new(chart, null);
        else if (page.Value == Page.LibraryCollection && CollectionTrackView.IsAncestorOf(source) &&
            displayedCollection?.Playlist?.Urn.Contains(":trending-by-genre:", StringComparison.Ordinal) == true && activeCollection is { } collection)
        {
            var tracks = collection.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray();
            origin = new(new(displayedCollection, new(tracks, collection.NextHref)), PagePlaybackFilter);
        }
        return OpenTrackPageAsync(track, originChart: origin);
    }

    private Task OpenTrackPageAsync(SoundCloudTrack track, TrackSection section = TrackSection.Overview, bool reload = false, ChartOrigin? originChart = null)
    {
        if (!reload && page.Value == Page.Track && trackDetailState?.Track.Id == track.Id)
            return OpenTrackSectionAsync(section);
        return NavigateRouteAsync(new NavigationRoute(Page.Track, Track: track, TrackSection: section) { OriginChart = originChart }, async generation =>
        {
            var token = loading!.Token;
            trackDetailSection.Value = section; failedTrackSectionCursor = null;
            trackDetailState = new(track, new([], null), new([], null)) { CommentSort = preferences.CommentSort };
            RenderTrackDetail();
            if (demo && api.Session == null)
            {
                trackDetailState = trackDetailState with { CommentsLoading = false, RelatedLoading = false, SidebarLoading = false, MetadataLoading = false };
                RenderTrackDetail(); return;
            }
            Run(LoadFollowingAsync);
            // These sections are independent: a slow comments response must not hold
            // the title, cover or waveform behind a loading screen.
            await Task.WhenAll(LoadTrackDetailMetadataAsync(track.Id, generation, token),
                LoadTrackDetailCommentsAsync(track.Id, generation, token), LoadTrackDetailRelatedAsync(track.Id, generation, token),
                LoadTrackDetailSidebarAsync(track.Id, generation, token),
                section == TrackSection.Overview ? Task.CompletedTask : LoadTrackSectionAsync(section, generation, token));
        });
    }

    private bool IsTrackDetailCurrent(long id, long generation) => !disposed && page.Value == Page.Track &&
        generation == navigationGeneration && trackDetailState?.Track.Id == id;

    private void BeginTrackResize()
    {
        firstTrackWheelAfterResize = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!OperatingSystem.IsWindows() || Window.WindowState == WindowState.Minimized)
        {
            CompleteTrackResizePaint();
            return;
        }
        trackResizePaintPending = true;
        if (trackResizeCoalescer.IsEnabled) return;
        // WM_PAINT can arrive before the first wheel message. Give input one
        // native message-loop turn to join the resized frame. With no wheel,
        // the low-priority Win32 timer releases the paint on its own.
        trackResizeCoalescingStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        trackResizeCoalescer.Start();
    }

    private bool HoldTrackResizeFrame() => trackResizeCoalescer.IsEnabled && page.Value == Page.Track &&
        System.Diagnostics.Stopwatch.GetElapsedTime(trackResizeCoalescingStarted).TotalMilliseconds < 32;

    private void EndTrackResizeCoalescing() => ReleaseTrackResizeCoalescing(invalidate: true);

    private bool ReleaseTrackResizeCoalescing(bool invalidate)
    {
        if (!trackResizeCoalescer.IsEnabled) return false;
        trackResizeCoalescer.Stop();
        if (invalidate) Window.InvalidateVisual();
        // Repost the native wake for work that remained queued during resize.
        Application.Current.Dispatcher!.BeginInvoke(DispatcherPriority.Background, static () => { });
        return true;
    }

    private void PaintResizedTrackWindow()
    {
        // The wheel has updated the offset. Present it before another native
        // message can spend the same frame on layout or loading work.
        Window.PerformLayout();
        const uint invalidate = 0x0001, noErase = 0x0020, noChildren = 0x0040, updateNow = 0x0100;
        var header = startupHeader as ShellHeader;
        var reuse = !expandedHost.IsVisible && !InAppPopup.IsPresenting(Window) &&
            !shellMenus.Any(menu => menu.Layer.Reveal > 0) &&
            header?.ReuseBlurForResizedFrame() == true;
        var previousPlayerRasterReuse = playerBackdrop.ReuseRasterForResize;
        var renderLoop = Application.Current.RenderLoopSettings;
        var vsync = renderLoop.VSyncEnabled;
        playerBackdrop.ReuseRasterForResize |= reuse;
        // This synchronous input frame goes through the composited swap chain.
        // Let the compositor pick it up without making the UI wait for vblank.
        if (reuse) renderLoop.VSyncEnabled = false;
        try { _ = RedrawTrackWindow(Window.Handle, 0, 0, invalidate | noErase | noChildren | updateNow); }
        finally
        {
            renderLoop.VSyncEnabled = vsync;
            playerBackdrop.ReuseRasterForResize = previousPlayerRasterReuse;
            if (reuse) header!.ResumeBlurCapture();
        }
        if (reuse)
        {
            header!.InvalidateVisual();
            playerBackdrop.InvalidateVisual();
            playerPlayButton.InvalidateVisual();
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "RedrawWindow")]
    private static partial int RedrawTrackWindow(nint window, nint updateRect, nint updateRegion, uint flags);

    private void CompleteTrackResizePaint()
    {
        trackResizePaintPending = false;
        trackResizePaint?.TrySetResult();
        trackResizePaint = null;
    }

    private void TrackWindowFramePresented()
    {
        CompleteTrackResizePaint();
        if (!OperatingSystem.IsWindows() || disposed || page.Value != Page.Track || trackPageWorkQueued ||
            Window.WindowState == WindowState.Minimized || !workspace.IsVisible) return;
        var glass = expandedHost.IsVisible ? null : trackDetailGlass;
        glass?.RefreshArtwork(keepCurrent: TrackScrollInMotion());
        if (stagedCommentRows == null && !CanPrepareTrackGlass(glass)) return;
        trackPageWorkQueued = true;
        Application.Current.Dispatcher!.BeginInvoke(DispatcherPriority.Background, () =>
        {
            trackPageWorkQueued = false;
            if (disposed || page.Value != Page.Track || trackResizePaintPending) return;
            // One potentially expensive update per presented frame. The
            // current blur stays visible while the next sample is pending.
            if (!expandedHost.IsVisible && CanPrepareTrackGlass(glass) && glass!.Prepare()) return;
            if (stagedCommentRows != null) AppendTrackCommentBatch();
        });
    }

    private bool CanPrepareTrackGlass(CoverGlassBackdrop? glass) => glass is { NeedsPrepare: true } &&
        !(glass.CanReuseWhileScrolling && TrackScrollInMotion());

    private bool TrackScrollInMotion() => smoothScrolls.TryGetValue(shellScroll, out var motion) && motion.IsRunning;

    // Network results can arrive between WM_SIZE and the new frame. Keep
    // creating comment rows and sidebar controls off that first paint's path.
    private Task WaitForTrackResizePaintAsync(CancellationToken token) =>
        trackResizePaintPending && Window.WindowState != WindowState.Minimized
            ? (trackResizePaint ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(token)
            : Task.CompletedTask;

    private long trackLikeRevision, trackRepostRevision;

    private void UpdateTrackSocialDetails(long trackId, bool selected, bool repost)
    {
        TrackDetailState Apply(TrackDetailState state)
        {
            long? Count(long? value) => value is { } count ? Math.Max(0, count + (selected ? 1 : -1)) : null;
            if (!repost) return state with { Track = state.Track with { LikesCount = Count(state.Track.LikesCount) } };
            state = state with { Track = state.Track with { RepostsCount = Count(state.Track.RepostsCount) } };
            if (state.Sections.TryGetValue(TrackSection.Reposts, out var list) && me is { } actor)
                state = state with { Sections = new Dictionary<TrackSection, LibraryPage>(state.Sections) {
                    [TrackSection.Reposts] = ChangeMembership(list, UserItem(actor), selected) } };
            return state;
        }
        foreach (var entry in navigationHistory)
            if (entry.Snapshot is { Detail: { } detail } snapshot && detail.Track.Id == trackId)
                entry.Snapshot = snapshot with { Detail = Apply(detail) };
        if (trackDetailState?.Track.Id != trackId) return;
        if (repost) ++trackRepostRevision; else ++trackLikeRevision;
        trackDetailState = Apply(trackDetailState);
        if (page.Value != Page.Track) return;
        RenderTrackDetailHeader();
        if (repost && trackDetailSection.Value == TrackSection.Reposts) RenderTrackSection();
    }

    private async Task LoadTrackDetailMetadataAsync(long id, long generation, CancellationToken token)
    {
        var commentsRevision = trackCommentCountRevision;
        var likesRevision = trackLikeRevision;
        var repostsRevision = trackRepostRevision;
        try
        {
            // Publish the whole byline once both independent responses are ready.
            // A later quality response must not insert HD into an already visible row.
            var metadata = api.GetTrackAsync(id, token);
            var quality = LoadTrackDetailQualityAsync(id, token);
            await Task.WhenAll(metadata, quality);
            var track = await metadata;
            var upload = await quality;
            await WaitForTrackResizePaintAsync(token);
            if (!IsTrackDetailCurrent(id, generation)) return;
            if (likesRevision != trackLikeRevision) track = track with { LikesCount = trackDetailState!.Track.LikesCount };
            if (repostsRevision != trackRepostRevision) track = track with { RepostsCount = trackDetailState!.Track.RepostsCount };
            if (commentsRevision != trackCommentCountRevision) track = track with { CommentCount = trackDetailState!.Track.CommentCount };
            trackDetailState = trackDetailState! with { Track = track, Upload = upload, MetadataLoading = false };
            RenderTrackDetailHeader();
            RenderTrackDetailComments();
            await LoadTrackDetailArtworkAsync(track, generation);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            if (!IsTrackDetailCurrent(id, generation)) return;
            trackDetailState = trackDetailState! with { MetadataError = FriendlyError(error), MetadataLoading = false };
            RenderTrackDetailHeader();
        }
    }

    private async Task<TrackUpload?> LoadTrackDetailQualityAsync(long id, CancellationToken token)
    {
        try
        {
            return await api.GetTrackUploadAsync(id, token);
        }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            // Quality is optional metadata. Unknown uploads have no badge.
            Pookie.Logging.AppLog.Failure("Pookie.Track", "Не удалось получить формат исходного файла", error, Serilog.Events.LogEventLevel.Debug);
            return null;
        }
    }

    private void RenderTrackDetailQuality()
    {
        var upload = trackDetailState?.Upload;
        var visible = trackDetailState is { MetadataLoading: false } && upload?.IsLossless == true;
        trackDetailHdGroup.IsVisible = trackDetailHd.IsVisible = visible;
        if (!visible || upload == null) { trackDetailHd.Hint(null); return; }
        var codec = upload.Codec!.Trim().ToUpperInvariant();
        if (codec.StartsWith("PCM_") && codec.Length > 5 && "SUF".Contains(codec[4]))
        {
            var bits = new string(codec.Skip(5).TakeWhile(char.IsAsciiDigit).ToArray());
            if (bits.Length > 0) codec = UiText.Format("audio.format.pcm", bits);
        }
        var details = new List<string> { codec };
        if (upload.SampleRate is > 0) details.Add(UiText.Compose($"{(upload.SampleRate.Value / 1000d).ToString("0.###", CultureInfo.CurrentCulture)}{UiText.Get("audio.sampleRate.unit")}"));
        if (upload.Channels is > 0) details.Add(upload.Channels == 1 ? UiText.Get("audio.channels.mono") : upload.Channels == 2 ? UiText.Get("audio.channels.stereo") : UiText.Format("audio.format.channels", upload.Channels));
        trackDetailHd.Hint(UiText.Compose($"{UiText.Get("track.audio.losslessUpload")}{UiText.Join(" · ", details)}"));
    }

    private async Task LoadTrackDetailCommentsAsync(long id, long generation, CancellationToken token, string? cursor = null)
    {
        var sort = trackDetailState?.CommentSort ?? "NEWEST";
        var revision = trackCommentsRevision;
        try
        {
            var result = cursor == null ? await api.GetTrackCommentsAsync(id, token, sort) : await api.GetTrackCommentsNextAsync(id, cursor, token, sort);
            await WaitForTrackResizePaintAsync(token);
            if (!IsTrackDetailCurrent(id, generation) || revision != trackCommentsRevision || trackDetailState!.CommentSort != sort) return;
            var comments = cursor == null ? result.Comments : trackDetailState!.Comments.Comments.Concat(result.Comments).DistinctBy(comment => comment.Id).ToArray();
            trackDetailState = trackDetailState! with { Comments = new(comments, result.NextHref == cursor ? null : result.NextHref), CommentsLoading = false, CommentsError = "" };
            if (!OperatingSystem.IsWindows())
            {
                RenderTrackDetailComments();
                return;
            }
            FinishStagedComments();
            stagedCommentRows = comments;
            var rowsReady = stagedCommentsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RenderTrackDetailComments();
            await rowsReady.Task.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            if (!IsTrackDetailCurrent(id, generation) || revision != trackCommentsRevision || trackDetailState!.CommentSort != sort) return;
            trackDetailState = trackDetailState! with { CommentsLoading = false, CommentsError = FriendlyError(error) };
            RenderTrackDetailComments();
        }
    }

    private async Task LoadTrackDetailRelatedAsync(long id, long generation, CancellationToken token)
    {
        try
        {
            var result = await api.GetRelatedTracksAsync(id, token);
            await WaitForTrackResizePaintAsync(token);
            if (!IsTrackDetailCurrent(id, generation)) return;
            trackDetailState = trackDetailState! with { Related = result, RelatedLoading = false };
            RenderTrackDetailRelated();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SoundCloudException or HttpRequestException or System.Text.Json.JsonException)
        {
            if (!IsTrackDetailCurrent(id, generation)) return;
            trackDetailState = trackDetailState! with { RelatedLoading = false, RelatedError = FriendlyError(error) };
            RenderTrackDetailRelated();
        }
    }

    private async Task MoreTrackCommentsAsync()
    {
        if (trackDetailState is not { CommentsLoading: false } state) return;
        trackDetailState = state with { CommentsLoading = true, CommentsError = "" };
        RenderTrackDetailComments();
        // A failed first page can be retried through the same action.
        await LoadTrackDetailCommentsAsync(state.Track.Id, navigationGeneration, loading!.Token, state.Comments.NextHref);
    }

    private async Task LoadTrackDetailArtworkAsync(SoundCloudTrack track, long generation)
    {
        var sourceTask = GetLibraryArtworkAsync(track);
        var backdropTask = LoadTrackDetailBackdropAsync(track, generation, sourceTask);
        var samplesTask = GetTrackWaveformAsync(track);
        var avatarTask = SharedArtworkAsync(track.User?.AvatarUrl);
        try
        {
            var source = await sourceTask;
            if (!IsTrackDetailArtworkCurrent(track, generation)) return;
            SetCardArtwork(trackDetailCover, source, track.ArtworkUrl ?? track.User?.AvatarUrl, finished: true);
            var samples = await samplesTask;
            if (!IsTrackDetailArtworkCurrent(track, generation)) return;
            if (samples != null && trackDetailState!.Track.WaveformUrl == track.WaveformUrl && !ReferenceEquals(renderedTrackDetailSamples, samples))
            { renderedTrackDetailSamples = samples; trackDetailWaveform.SetSamples(samples); }
            var avatar = await avatarTask;
            if (IsTrackDetailArtworkCurrent(track, generation)) trackDetailAvatar.Source = avatar != null ? avatar : Icons.Source("user");
        }
        finally { await backdropTask; }
    }

    private void RenderTrackDetail()
    {
        if (trackDetailState == null) return;
        renderedTrackDetailSamples = null; trackDetailWaveform.SetSamples([]); trackDetailBackdrop.Source = null;
        trackDetailScrim.Background = ArtworkBackdrop.CardScrim;
        trackDetailWaveform.OnArtwork = false;
        trackDetailGlass?.RefreshArtwork();
        var track = trackDetailState.Track;
        SetCardArtwork(trackDetailCover, libraryCoverCache.GetValueOrDefault(track.Id), track.ArtworkUrl ?? track.User?.AvatarUrl);
        trackDetailAvatar.Source = Icons.Source("user");
        RenderTrackDetailHeader(); RenderTrackDetailComments(); RenderTrackDetailRelated(); RenderTrackDetailSidebar(); RenderTrackSection();
        Run(() => LoadTrackDetailArtworkAsync(track, navigationGeneration));
    }

    private void RenderTrackDetailHeader()
    {
        if (trackDetailState is not { } state) return;
        var track = state.Track;
        // A late primary metadata response may still contain the preview length
        // after playback has resolved the full track through a regional source.
        if (audioReady && current is { } playing && playing.Id == track.Id && playing.DurationSeconds > track.DurationSeconds)
        {
            track = track with { Duration = playing.Duration, FullDuration = playing.FullDuration };
            trackDetailState = state = state with { Track = track };
        }
        RefreshTrackCanvas();
        RenderTrackCommentComposer();
        trackDetailTitle.Text = track.Title; trackDetailAuthor.Text = trackDetailAuthorName.Text = track.Author;
        trackDetailMeta.Text = UiText.Compose($"· {UiText.Join(" · ", new[] { track.Genre, DetailAge(track.CreatedAt) }.Where(value => !string.IsNullOrWhiteSpace(value)))}");
        RenderTrackDetailQuality();
        trackDetailMetadataLine.SetMetadataReady(track.Id, !state.MetadataLoading);
        trackDetailStats.Text = DetailCompactCount(track.PlaybackCount);
        trackDetailSidebarLikes.Text = DetailCompactCount(track.LikesCount);
        trackDetailSidebarReposts.Text = DetailCompactCount(track.RepostsCount);
        trackDetailCommentsTitle.Text = CommentHeading(track.CommentCount ?? state.Comments.Comments.Length);
        trackDetailDescription.Text = track.Description ?? "";
        trackDetailDescription.IsVisible = !string.IsNullOrWhiteSpace(track.Description);
        trackDetailLicense.Text = TrackLicense(track.License);
        trackDetailLicense.IsVisible = trackDetailLicense.Text.Length > 0;
        trackDetailAuthorStats.Text = string.Join("  ·  ", new[] {
            track.User?.FollowersCount is { } followers ? UiText.FollowerCount(followers) : null,
            track.User?.TrackCount is { } trackCount ? UiText.TrackCount(trackCount) : null }.Where(value => value != null));
        trackDetailDuration.Text = FormatTime(track.DurationSeconds);
        trackDetailError.Text = state.MetadataError;
        trackDetailError.IsVisible = state.MetadataError.Length > 0;
        RefreshTrackDetailPlayback(); RefreshFollowingButtons();
    }

    private void RefreshTrackDetailPlayback()
    {
        if (page.Value != Page.Track || trackDetailState is not { } state) return;
        var track = state.Track; var selected = track.Id == current?.Id;
        trackDetailPlayIcon.Source = Icons.Source(selected && isPlaying.Value ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
        trackDetailPlay.Hint(selected && isPlaying.Value ? UiText.Get("playback.pause") : UiText.Get("playback.play"));
        trackDetailWaveform.IsPlaying = selected && isPlaying.Value;
        RefreshTrackDetailPosition();
        var liked = IsTrackLiked(track);
        TrackButtons.SetGlyph(trackDetailHeart, liked ? "heart-filled" : "heart", liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetTextColor(trackDetailLikeCount, liked ? TrackButtons.OnSelected : TrackButtons.OnSurface);
        TrackButtons.SetLiked(trackDetailLike, liked, TrackButtons.Glass);
        RefreshRepostState();
        trackDetailLike.Hint(liked ? UiText.Get("likes.actions.remove") : UiText.Get("likes.actions.add"));
        trackDetailLikeCount.Text = DetailCount(track.LikesCount);
        TrackButtons.SetAvailability(trackDetailLike, CanLikeTrack(track), IsLikePending(track));
    }

    private void RefreshTrackDetailPosition()
    {
        if (page.Value != Page.Track || trackDetailState is not { } state) return;
        if (!TrackTimelineInViewport())
        {
            trackTimelineVisible = false;
            AdvanceTrackCommentPreview(0, false);
            return;
        }
        var selected = state.Track.Id == current?.Id;
        trackDetailWaveform.Progress = selected && state.Track.DurationSeconds > 0 ? likedPlaybackPosition / state.Track.DurationSeconds : 0;
        trackDetailPosition.Text = FormatTime(selected ? likedPlaybackPosition : 0);
        var playing = selected && isPlaying.Value && !expandedOpen && Window.IsActive && Window.WindowState != WindowState.Minimized;
        var previewingSeek = seekDragging || pendingSeek != null || seeking;
        AdvanceTrackCommentPreview(selected ? likedPlaybackPosition : 0, playing && !previewingSeek);
    }

    private bool TrackTimelineInViewport() => page.Value == Page.Track && workspace.IsVisible &&
        trackDetailWaveform.Bounds.IntersectsWith(trackDetailScroll.Bounds.Intersect(shellScroll.Bounds));

    private void RefreshTrackTimelineViewport()
    {
        var visible = TrackTimelineInViewport();
        if (visible == trackTimelineVisible) return;
        trackTimelineVisible = visible;
        // Hidden text changes dirty the hero's layout. Retain playback position
        // in the model and catch up when scrolling reveals the hero again.
        RefreshTrackDetailPosition();
    }

    private void RenderTrackDetailRelated()
    {
        if (trackDetailState is not { } state) return;
        var related = state.Related.Tracks.Where(track => track.Id != state.Track.Id).Take(6).ToArray();
        for (var i = 0; i < trackDetailRelatedRows.Count; i++)
        {
            var row = trackDetailRelatedRows[i]; row.Root.IsVisible = i < related.Length;
            BindCompactTrackRow(row, i < related.Length ? related[i] : null);
        }
        trackDetailRelatedStatus.Text = state.RelatedLoading ? UiText.Get("track.related.loading") : state.RelatedError.Length > 0 ? state.RelatedError : related.Length == 0 ? UiText.Get("track.related.empty") : "";
        trackDetailRelatedStatus.IsVisible = trackDetailRelatedStatus.Text.Length > 0;
    }

    private void RenderTrackDetailComments()
    {
        if (trackDetailState is not { } state) return;
        trackCommentSortLabel.Text = CommentSortLabel(state.CommentSort);
        trackDetailCommentsTitle.Text = CommentHeading(state.Track.CommentCount ?? state.Comments.Comments.Length);
        trackDetailCommentsStatus.Text = state.CommentsLoading ? "" : state.CommentsError.Length > 0 ? state.CommentsError : state.Comments.Comments.Length == 0 ? UiText.Get("track.comments.empty") : "";
        trackDetailCommentsStatus.IsVisible = trackDetailCommentsStatus.Text.Length > 0;
        var comments = state.Comments.Comments;
        var changed = renderedCommentsTrack != state.Track.Id || renderedCommentsDuration != state.Track.DurationSeconds || !comments.SequenceEqual(renderedComments);
        if (stagedCommentRows != null && !ReferenceEquals(stagedCommentRows, comments)) FinishStagedComments();
        if (renderedCommentsTrack != state.Track.Id || renderedCommentsDuration != state.Track.DurationSeconds || renderedCommentsViewer != (me?.Id ?? 0) ||
            !comments.Take(renderedCommentCount).SequenceEqual(renderedComments.Take(renderedCommentCount)))
        {
            trackDetailComments.Clear(); renderedCommentCount = 0; renderedCommentsTrack = state.Track.Id;
            renderedCommentsDuration = state.Track.DurationSeconds;
            renderedCommentsViewer = me?.Id ?? 0;
        }
        // Keep existing rows and their decoded avatars when another page arrives.
        renderedComments = comments;
        if (stagedCommentRows == null)
            while (renderedCommentCount < comments.Length) AddTrackCommentRow(state.Track);
        else if (renderedCommentCount == comments.Length) FinishStagedComments();
        else trackDetailComments.InvalidateVisual();
        UpdateTrackCommentLoading(state);
        if (changed) RenderTrackCommentMarkers();
        ((TextBlock)trackDetailMoreComments.Content!).Text = state.CommentsError.Length > 0 ? UiText.Get("common.retryDownload") : UiText.Get("comments.loadMore");
    }

    private void AppendTrackCommentBatch()
    {
        if (trackDetailState is not { } state || !ReferenceEquals(state.Comments.Comments, stagedCommentRows))
        {
            FinishStagedComments();
            return;
        }
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var limit = Math.Min(renderedCommentCount + 4, renderedComments.Length);
        while (renderedCommentCount < limit)
        {
            AddTrackCommentRow(state.Track);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 3) break;
        }
        if (renderedCommentCount == renderedComments.Length) FinishStagedComments();
        UpdateTrackCommentLoading(state);
    }

    private void AddTrackCommentRow(SoundCloudTrack track)
    {
        trackDetailComments.Add(TrackCommentView(renderedComments[renderedCommentCount], track));
        renderedCommentCount++;
    }

    private void FinishStagedComments()
    {
        stagedCommentRows = null;
        stagedCommentsReady?.TrySetResult();
        stagedCommentsReady = null;
    }

    private void UpdateTrackCommentLoading(TrackDetailState state)
    {
        trackCommentsLoadingView.SetLoading(renderedCommentCount == 0 && (state.CommentsLoading || stagedCommentRows != null));
        trackDetailMoreComments.IsVisible = !state.CommentsLoading && stagedCommentRows == null &&
            (state.Comments.NextHref != null || state.CommentsError.Length > 0);
    }

    private static string CommentHeading(long count) => UiText.Compose($"{DetailCount(count)} {UiText.Plural(count, "comments.count")}");

    private static string DetailCount(long? count) => count is { } value ? value.ToString("N0", CultureInfo.CurrentCulture) : "—";
    private static string DetailCompactCount(long? count) => count switch
    {
        >= 1_000_000 => (count.Value / 1_000_000d).ToString("0.##", CultureInfo.CurrentCulture) + "M",
        >= 10_000 => (count.Value / 1_000d).ToString("0.#", CultureInfo.CurrentCulture) + "K",
        _ => DetailCount(count)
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

    private void AttachTrackTitle(TextBlock title, Func<SoundCloudTrack?> track)
    {
        title.Cursor = CursorType.Hand;
        AttachTextLinkHover(title, normal => Color.FromArgb((byte)Math.Round(normal.A * .72), normal.R, normal.G, normal.B));
        title.MouseDown += args =>
        {
            if (args.Button != MouseButton.Left || track() is not { } item) return;
            args.Handled = true;
            Run(() => OpenTrackFromRowAsync(item, title));
        };
    }
}
