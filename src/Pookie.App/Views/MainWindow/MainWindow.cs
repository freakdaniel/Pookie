using Pookie.Localization;
using Pookie.App.Diagnostics;
using Pookie.App.Hosting;
using Pookie.App.Playback;
using Pookie.App.Browser;
using System.Net;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Audio;
using Pookie.Discord;
using Pookie.App.Preview;
using Pookie.App.Auth;
using Pookie.App.Storage;
using Pookie.SoundCloud;
using Pookie.Logging;
using Serilog.Events;

namespace Pookie.App;

internal sealed partial class MainWindow : IDisposable
{
    private readonly WindowEventController windowEvents;
    private Platform.DisplayMetrics Display => windowEvents.Display;

    // The title selector still supplies accessibility text. These rows have
    // an explicit viewport width, so measuring every title cannot change it.
    private static ItemsControl ViewportList() => new() { PookieUseViewportWidth = true };

    private readonly WidevineSetup? widevineSetup;
    private readonly bool demo;
    private readonly bool isolatedRun;
    private readonly bool requireSignIn;
    private readonly ApplicationLifetime appLifetime;
    private readonly ApplicationStartup startup;
    private CancellationTokenSource lifetime => appLifetime.Cancellation;
    private CancellationTokenSource? login;
    private readonly ArtworkLoader artworkLoader;
    private readonly ArtworkPresenter covers;
    private Button profileButton = null!, settingsButton = null!, queueButton = null!;
    private readonly ShellMenus menus;
    private readonly TrackContextMenu trackMenu;
    private readonly ArtworkContextMenu artworkMenu;
    private readonly LyricsPanelController lyricPanel;
    private readonly HttpClient http;
    private readonly SoundCloudWebClient api;
    private readonly LrcRedSearch lyricSearch;
    private readonly RegionalPlaybackPool? regionalPlayback;
    private readonly PlaybackController playbackController;
    private readonly ObservableValue<string> query = new("");
    private readonly ObservableValue<string> profile = new(UiText.Get("account.status.signedOut"));
    private readonly ObservableValue<bool> signedIn = new(false);
    private readonly ObservableValue<string> status = new(UiText.Get("common.loading"));
    private readonly ObservableValue<string> heading = new(UiText.Get("search.music.heading"));
    private readonly ObservableValue<string> title = new(UiText.Get("player.chooseTrack"));
    private readonly ObservableValue<string> artist = new(UiText.Get("player.soundcloudMusic"));
    private readonly ObservableValue<string> currentTime = new("0:00");
    private readonly ObservableValue<string> totalTime = new("0:00");
    private readonly ObservableValue<string> audioStatus = new("");
    private readonly ObservableValue<bool> discordEnabled = new(true);
    private readonly List<SoundCloudTrack> tracks = [];
    private readonly DispatcherTimer timer;
    private readonly ListBox list;
    private readonly PlaybackTimeline timeline;
    private Slider progress => timeline.Slider;
    private readonly Image artwork;
    private readonly Image profileAvatar;
    private readonly Image profileMenuAvatar = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
    private readonly ItemsControl queueList;
    private readonly MaterialTooltipLayer tooltipLayer;
    private IAudioPlayer? player;
    private PresenceService? presence;
    private readonly SessionController sessions;
    private NativeBrowserSession? browser => sessions.Browser;
    private SoundCloudUser? me;
    private SoundCloudTrack? current;
    private string? nextHref;
    private bool paused => playbackController.Status.Paused;
    private bool audioPreparing => playbackController.Status.Preparing;
    private bool audioReady => playbackController.Status.Ready;
    private readonly ObservableValue<bool> playbackLoading = new(false);
    private bool disposed => appLifetime.Stopped;
    private long playGeneration => playbackController.Generation;
    /// <summary>Native application window that owns the player UI.</summary>
    public Window Window { get; }

    public MainWindow(AppRunOptions options, string brandFontFamily)
    {
        this.brandFontFamily = brandFontFamily;
        widevineSetup = options.RequireWidevineSetup ? options.WidevineSetupOverride ?? WidevineSetup.Default() : null;
        demo = options.Preview;
        requireSignIn = options.RequireSignIn;
        isolatedRun = options.IsolatedData || demo;
        enableSystemMedia = options.SystemMediaSession;
        appLifetime = new(isolatedRun);
        appLifetime.InitializeRuntime();
        dataPaths = appLifetime.Paths;
        configuration = new ConfigurationStore(dataPaths);
        imageDiskCache = new ImageDiskCache(dataPaths);
        _ = Task.Run(() => { try { imageDiskCache.Prune(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Failure("Pookie.Storage", "Не удалось очистить кеш обложек", error, LogEventLevel.Debug); } });
        configurationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300));
        configurationTimer.Tick += SaveConfiguration;
        var handler = new HttpClientHandler { AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli };
        if (Environment.GetEnvironmentVariable("POOKIE_PROXY") is { Length: > 0 } proxy) handler.Proxy = new WebProxy(proxy);
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };

        artworkLoader = new(http, imageDiskCache, lifetime.Token, () => Window!.DpiScale, () => disposed);
        covers = new(artworkLoader, () => playbackViewportMoving);
        api = new(http) { RequireSessionTransport = true };
        sessions = new(api, http, lifetime.Token);
        navigation = new(new(Page.Home), (left, right) => left.Matches(right), lifetime.Token);
        pageCoordinator = CreatePageCoordinator();
        library = new(api, demo, lifetime.Token, TimeProvider.System);
        overview = new(library, api, demo, () => me?.Id,
            items => PrepareCollectionArtworkAsync(items, lifetime.Token, preview: true), RefreshOverviewSections,
            (key, message) => { if (overviewSections.TryGetValue(key, out var section)) section.Empty.Text = message; },
            FriendlyError, lifetime.Token);
        homeController = new(api, library, TimeProvider.System);
        playbackHistory = new(api, TimeProvider.System);
        lyricSearch = new(http);
        regionalPlayback = RegionalPlaybackPool.FromEnvironment(enabledByDefault: !isolatedRun,
            cacheDirectory: !isolatedRun && options.AudioEnabled ? dataPaths.Cache : null);
        if (!isolatedRun && options.AudioEnabled && regionalPlayback != null)
            _ = Task.Run(() => regionalPlayback.VideoSearch.MonitorAsync(http, dataPaths.Cache));
        playbackController = new(api, new(api) { RegionalResolver = regionalPlayback }, http, dataPaths, lifetime.Token);
        RestoreConfiguration();
        ObserveConfiguration();
        SaveConfiguration();
        InitializePlaybackQueue();
        lyricPanel = new(dataPaths.Cache, lyricSearch, new(
            Window: () => Window!, Player: () => fullPlayer, Settings: () => preferences,
            Disposed: () => disposed, AudioReady: () => audioReady,
            Playing: () => isPlaying.Value && !playbackLoading.Value,
            Seek: time => { progress.Value = Math.Clamp(time, 0, progress.Maximum); FlushSeek(); },
            Scrolls: smoothScrolls, Status: status, OpenExternal: OpenExternalUrl, Run: Run, Lifetime: lifetime.Token));
        if (options.AudioEnabled)
        {
            try
            {
                var native = new SoundFlowPlayer(options.SilentAudio, SoundCloudWebClient.IsPlaybackUri);
                player = OperatingSystem.IsWindows() ? new WindowsPlayReadyAudioPlayer(
                    new WindowsAudioPlayer(native, () => browser), http, SoundCloudWebClient.IsMediaUri,
                    Path.Combine(new AppDataPaths().Cache, "PlayReady")) : native;
                audioStatus.Value = OperatingSystem.IsWindows() ? UiText.Get("audio.backend.playReady") : UiText.Get("audio.backend.soundFlow");
            }
            catch (Exception error) { AppLog.Failure("Pookie.Audio", "Не удалось запустить аудио", error); audioStatus.Value = error.Message; }
        }
        else audioStatus.Value = UiText.Get("audio.disabledForTesting");
        if (options.DiscordPresence)
        {
            try { presence = new PresenceService(); }
            catch (Exception error) when (error is InvalidOperationException or IOException)
            { AppLog.Failure("Pookie.Discord", "Discord Presence недоступен", error, LogEventLevel.Debug); }
        }
        if (presence != null) presence.Enabled = discordEnabled.Value;
        ApplyMusicVolume();

        var dialogs = new LibraryDialogContext(api, () => me, demo, () => disposed, lifetime.Token,
            () => Window!, Run, status, FriendlyError, artworkLoader, covers, InvalidatePlaylistLibrary);
        playlistEdits = new(dialogs, new(libraryState, overview, page, () => navigationGeneration,
            RenderLibrarySection, RefreshOverviewSections, OnPlaylistDeletedAsync));
        playlistEditor = new(dialogs, playlistEdits);
        menus = new(() => Window!, queueOpen, () => chats!.Composer.CloseAttachMenu());
        artworkMenu = new(() => Window!, (image, owner) => chats!.Viewer!.OpenArtwork(image.Source, image.Title, owner, image.Link),
            source => Run(() => CopyArtworkAsync(source)), CopyText, image => Run(() => SaveArtworkAsAsync(image)));

        chats = CreateChatPage();
        sharing = CreateShareDialog(dialogs);

        trackMenu = new(playbackQueue, RefreshQueue, (track, row) => Run(() => OpenTrackFromRowAsync(track, row)),
            track => Run(() => StartTrackRadioAsync(track)), CanStartTrackRadio, EnqueueTrack,
            track => Run(() => OpenPlaylistPickerAsync(track)), () => me != null && !demo, sharing.OpenTrack,
            CopyTrackLink, track => Run(() => ToggleTrackRepostAsync(track)), CanRepostTrack);
        trackDetails = CreateTrackDetails();
        list = CreateTrackList();
        queueList = CreatePlaybackQueueList();
        var slider = ThinSlider().Minimum(0).Maximum(1).Value(0).OnValueChanged(QueueSeek)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) EndSeekDrag(); });
        timeline = new(slider, currentTime, totalTime,
            () => !disposed && audioReady && !paused && !seekDragging && !seeking && pendingSeek == null,
            () => libraryHoverSuspended ? Window?.DpiScale ?? 0 : 0);
        seekTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(160));
        seekTimer.Tick += FlushSeek;
        artwork = Icons.View("music-notes", 48).StretchMode(Stretch.UniformToFill);
        profileAvatar = new Image().Width(30).Height(30).StretchMode(Stretch.UniformToFill);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(PlaybackTimeline.PollIntervalMs));
        timer.Tick += Poll;

        startup = CreateStartup(options);
        Window = new Window().Title("Pookie")
            .Icon(IconSource.FromResource(typeof(MainWindow).Assembly, "Pookie.App.Assets.Branding.app-icon.ico"))
            .Resizable(DefaultWindowWidth, 840, minWidth: 1000, minHeight: 680).StartCenterScreen()
            .Padding(0).Background(Surface).StyleSheet(PopupAppearance.CreateStyles())
            .Content(Layout());
        tooltipLayer = new MaterialTooltipLayer(Window);
        tooltipLayer.PreparePresentation = sharing.PrepareTooltipAsync;
        tooltipLayer.PresentationEnded = () =>
        {
            if (!tooltipLayer.IsVisible && !tooltipLayer.Preparing) sharing.ResumeFromTooltip();
        };
        windowEvents = CreateWindowEvents();
        chats.Composer.InitializeInput();
        InitializeSearchInput();
    }

    private CancellationToken BeginLoad()
    {
        if (page.Value is Page.Home or Page.Feed) homeLoadingView.SetLoading(true);
        status.Value = UiText.Get("common.loading");
        return navigation.RenewLoad();
    }

    private Task SearchAsync() => SearchAsync(preferences.RememberSearchSection ? (SearchSection)preferences.LastSearchSection : SearchSection.All);

    private async Task SearchAsync(SearchSection section)
    {
        if (!CanUseWorkspace) return;
        var search = query.Value.Trim();
        if (search.Length == 0) { status.Value = UiText.Get("search.input.help"); return; }
        if (demo) { status.Value = UiText.Get("demo.search.unavailable"); return; }
        var isLink = SoundCloudWebClient.IsSoundCloudUrl(search);
        if (isLink) { await OpenSearchLinkAsync(search); return; }
        if (preferences.LastSearchSection != (int)section)
        { preferences = preferences with { LastSearchSection = (int)section }; configurationTimer.Stop(); configurationTimer.Start(); }
        await pageCoordinator.LoadAsync(new(Page.Search, Search: search, Section: section), async generation =>
        {
            var token = BeginLoad();
            searchSection.Value = section; searchHeading.Value = UiText.Format("search.results.query", search);
            searchStatus.Value = UiText.Get("search.empty.suggestion");
            var regular = api.SearchResultsAsync(search, section, token);
            var matches = section is SearchSection.All or SearchSection.Tracks
                ? lyricSearch.FindAsync(search, (title, cancellation) => api.SearchResultsAsync(title, SearchSection.Tracks, cancellation), token)
                : Task.FromResult(Array.Empty<LyricSearchMatch>());
            await ShowSearchResultsAsync(regular, matches, search, section, generation, token);
        });
    }

    private Task LikesAsync(bool showAll = false) => pageCoordinator.LoadAsync(new(showAll ? Page.LibraryTracks : Page.Library), async _ =>
    {
        eyebrow.Value = UiText.Get("library.eyebrow"); heading.Value = UiText.Get("library.myLikes");
        if (demo) { RefreshLibraryCards(); status.Value = UiText.Get("demo.library.description"); return; }
        if (me == null) { BeginLoad(); ReplaceTracks(new([], null)); RefreshLibraryCards(); status.Value = UiText.Get("auth.required.libraryProfileHint"); return; }
        var token = BeginLoad();
        SetLikesLoading(libraryState.Likes == null);
        if (!showAll) Run(overview.RefreshAsync);
        if (libraryState.Likes != null) ReplaceTracks(libraryState.Likes);
        else ReplaceTracks(new([], null));
        RefreshLibraryCards();
        var userId = me.Id;
        long revision;
        TrackPage result;
        do
        {
            revision = confirmedLikeRevision;
            result = await api.GetLikesAsync(userId, token);
            await PrepareTrackArtworkAsync(result.Tracks, token, preview: !showAll, mode: showAll ? libraryState.LikesMode.Value : TrackViewMode.Cards);
            token.ThrowIfCancellationRequested();
        } while (revision != confirmedLikeRevision);
        libraryState.Likes = result;
        ReplaceTracks(result);
        likedIds.UnionWith(result.Tracks.Select(t => t.Id));
        UpdateLikeState();
        RefreshLibraryCards();
        status.Value = UiText.Get("likes.library.description");
        RefreshOverviewSections();
    });

    private async Task MoreAsync()
    {
        if (!CanUseWorkspace) return;
        if (nextHref == null) return;
        libraryState.LikesError.Value = "";
        var target = nextHref;
        var generation = navigationGeneration;
        var session = api.Session;
        var token = navigation.Token;
        TrackPage result;
        long revision;
        do
        {
            revision = confirmedLikeRevision;
            result = await api.GetNextPageAsync(target, token);
            token.ThrowIfCancellationRequested();
            if (disposed || generation != navigationGeneration || api.Session != session || nextHref != target) return;
        } while (revision != confirmedLikeRevision && page.Value == Page.LibraryTracks);
        var ids = tracks.Select(t => t.Id).ToHashSet();
        tracks.AddRange(result.Tracks.Where(t => ids.Add(t.Id)));
        nextHref = result.NextHref;
        RefreshList();
    }

    private void ReplaceTracks(TrackPage page) { tracks.Clear(); tracks.AddRange(page.Tracks); nextHref = page.NextHref; RefreshList(); }
    private void RefreshList()
    {
        SetPageItems(list, tracks, LoadingRowStyle.Compact);
        if (!libraryState.LikesLoading && page.Value is (Page.Library or Page.LibraryTracks)) libraryState.Likes = new(tracks.ToArray(), nextHref);
        RefreshLikedViews();
    }

    private void RememberPlayerTrack(SoundCloudTrack track)
    {
        if (!preferences.RestoreLastTrack || me is not { Id: > 0 } account) return;
        var snapshot = new LastPlayerTrack(account.Id, track.Id, track.Title, track.Duration, track.FullDuration,
            track.ArtworkUrl, track.PermalinkUrl, track.User?.Id ?? 0, track.Author, track.User?.PermalinkUrl, track.User?.AvatarUrl,
            track.Sharing, track.PublisherMetadata);
        if (preferences.LastTrack == snapshot) return;
        preferences = preferences with { LastTrack = snapshot };
        SaveConfiguration();
    }

    private void RestoreLastPlayerTrack()
    {
        if (current != null || !preferences.RestoreLastTrack || me is not { Id: > 0 } account ||
            preferences.LastTrack is not { Id: > 0 } saved || saved.AccountId != account.Id ||
            string.IsNullOrWhiteSpace(saved.Title) || !ValidDuration(saved.Duration) || !ValidDuration(saved.FullDuration)) return;
        static bool ValidDuration(double milliseconds) => milliseconds >= 0 && milliseconds < TimeSpan.MaxValue.TotalMilliseconds;
        var track = new SoundCloudTrack { Id = saved.Id, Title = saved.Title, Duration = saved.Duration, FullDuration = saved.FullDuration,
            Sharing = saved.Sharing, PublisherMetadata = saved.PublisherMetadata,
            ArtworkUrl = saved.ArtworkUrl, PermalinkUrl = saved.PermalinkUrl,
            User = new() { Id = saved.ArtistId, Username = saved.Artist, PermalinkUrl = saved.ArtistUrl, AvatarUrl = saved.AvatarUrl } };
        var entry = SelectPlaybackTrack(track);
        playbackQueue.SetPreparation(entry.EntryId, PlaybackPreparation.Stopped);
        PresentPlayerTrack(track, playbackController.Stop(), prepareAudio: false);
    }

    private void PresentPlayerTrack(SoundCloudTrack track, long generation, bool prepareAudio)
    {
        if (current?.Id == track.Id && string.Equals(track.Sharing, "public", StringComparison.OrdinalIgnoreCase))
            StopCanvasPlayback();
        else StopCanvas();
        current = track;
        RefreshPlayerRepostState();
        lyricPanel.BeginTrack(track);
        playbackController.Present(prepareAudio);
        isPlaying.Value = playbackLoading.Value = prepareAudio;
        RefreshPlayerTimeline();
        advancing = false;
        title.Value = track.Title; artist.Value = track.Author;
        likedPlaybackPosition = 0;
        currentTime.Value = "0:00"; totalTime.Value = TrackText.FormatTime(track.DurationSeconds);
        timeline.Buffer.Reset();
        fullPlayer.Buffer.Reset();
        timeline.SetDuration(track.DurationSeconds, reset: true);
        var fullArtwork = artworkLoader.LibraryCoverCache.GetValueOrDefault(track.Id);
        var cachedArtwork = fullArtwork ?? artworkLoader.CoverCache.GetValueOrDefault(track.Id);
        SetPlayerArtwork(cachedArtwork, generation, pending: cachedArtwork == null);
        ShowCompactPlayerBar();
        RefreshLikedPlayback(); UpdateLikeState(); RefreshQueue();
        // An older compact-row thumbnail may be shown immediately, but must not
        // suppress loading the full-size cover used by fullscreen and cards.
        if (fullArtwork == null) Run(() => LoadArtworkAsync(track, generation));
        UpdateSystemMedia();
    }

    private async Task PlayAsync(SoundCloudTrack track, bool queueAdvance = false, int unavailableSkips = 0)
    {
        if (!CanUseWorkspace) return;
        if (player == null) { status.Value = audioStatus.Value; return; }
        var selectionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        CancelSeek();
        var generation = playbackController.Begin();

        // Selection is immediate; resolving and preparing audio must not hold back the UI.
        var queueEntry = SelectPlaybackTrack(track);
        playbackQueue.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Preparing);
        PresentPlayerTrack(track, generation, prepareAudio: true);
        Run(() => queueLoader.EnsureAheadAsync());
        if (!IsLibrary(page.Value)) status.Value = UiText.Get("playback.status.loadingStream");
        AppLog.For("Pookie.Playback").Debug("Выбор трека {TrackId}: обновление интерфейса {DurationMs:F1} мс",
            track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(selectionStarted).TotalMilliseconds);

        try
        {
            var prepared = await playbackController.PrepareAsync(generation, player, track, demo ? DemoSource : null,
                () => preferences.NormalizeVolume, () => status.Value = UiText.Get("drm.playback.preparing"));
            if (prepared == null || generation != playGeneration || disposed) return;
            track = prepared.Track;
            var readyStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            current = track;
            RefreshPlayerRepostState();
            unavailableRecommendations.Remove(track.Id);
            BeginPlaybackHistory(queueEntry);
            lyricPanel.RefreshMetadata(track);
            playbackQueue.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Ready, track);
            RefreshQueue();
            title.Value = track.Title; artist.Value = track.Author;
            library.Played(track);
            if (page.Value == Page.LibraryHistory) RenderLibrarySection();
            RefreshHomeShortcuts();
            RefreshOverviewSections();
            playbackController.ConfirmReady(player);
            RefreshCanvas();
            RememberPlayerTrack(track);
            if (trackDetails.State?.Track.Id == track.Id)
            {
                trackDetails.RenderTrackDetailHeader();
                trackDetails.Comments.Render();
            }
            if (!IsLibrary(page.Value))
                status.Value = demo ? UiText.Get("demo.audio.playing") : prepared.Transport == AudioTransport.WidevineHls
                    ? UiText.Get("playback.status.protectedStream") : UiText.Get("playback.status.fullStream");
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: обновление готового интерфейса {DurationMs:F1} мс",
                track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(readyStarted).TotalMilliseconds);
        }
        catch (Exception error)
        {
            // A superseded request must not reset the newly selected track or report its error.
            if (generation != playGeneration || disposed) return;
            playbackQueue.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Failed);
            playbackController.Fail(); isPlaying.Value = false; RefreshLikedPlayback();
            if (RememberUnavailableRecommendation(track, error) && (playbackQueue.Context?.Kind == PlaybackContextKind.Radio || queueEntry.Origin == PlaybackEntryOrigin.Recommendation))
            {
                await ContinueAfterUnavailableRecommendationAsync(generation, unavailableSkips);
                return;
            }
            throw;
        }
        finally
        {
            if (generation == playGeneration && !disposed)
            {
                playbackController.FinishPreparation();
                playbackLoading.Value = false;
                if (!audioReady) presence?.Clear();
                UpdateSystemMedia();
            }
        }
    }

    private string DemoSource(long id)
    {
        var source = DemoAudio.Create(220 + id * 110);
        appLifetime.TrackDemoFile(source);
        return source;
    }
    private Task ToggleAsync()
    {
        // An explicit transport action takes ownership from automatic video suspension.
        videoMusicGeneration = null; videoMusicPaused = false;
        if (current == null)
        {
            if (playbackQueue.Snapshot.CanNext) return SkipAsync(1);
            if (tracks.Count == 0) return Task.CompletedTask;
            SetQueue(tracks[0]); return PlayAsync(tracks[0], queueAdvance: true);
        }
        if (!audioPreparing && !audioReady) return PlayAsync(current);
        SetPlaybackPaused(!paused);
        return Task.CompletedTask;
    }
    private void SetPlaybackPaused(bool value)
    {
        playbackController.SetPaused(player, value);
        isPlaying.Value = !paused;
        RefreshLikedPlayback();
        if (paused) presence?.Clear();
        UpdateSystemMedia();
    }
    private async Task ConnectSoundCloudAsync()
    {
        if (demo) { status.Value = UiText.Get("demo.auth.restart"); return; }
        login?.Cancel(); login?.Dispose();
        login = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        login.CancelAfter(TimeSpan.FromMinutes(10));
        var token = login.Token;
        await sessions.Disconnect();
        WebSession session;
        try
        {
            loginView.SetState(LoginButtonState.Waiting);
            session = (WebSession)await AuthorizeEmbeddedAsync(token);
            token.ThrowIfCancellationRequested();
            loginView.SetState(LoginButtonState.Connecting);
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && login?.Token == token)
        { status.Value = UiText.Get("auth.connection.expired"); return; }
        var connectedBrowser = CreateBrowserSession(session);
        var connectedProfile = await SessionController.VerifyLoginAsync(connectedBrowser, token);
        AttachBrowser(connectedBrowser);
        likedLoading?.Cancel(); likedTask = null;
        likedIds.Clear(); likedIdsReady = false; ResetReposts(); ResetFollowing();
        api.Session = connectedBrowser.Account;
        me = connectedProfile;
        ClearLibraryData();
        ResetNavigationHistory();
        profile.Value = me.Username;
        signedIn.Value = true;
        UpdateProfileAvatar(me);
        profileOpen.Value = false;
        RestoreLastPlayerTrack();
        await ShowWorkspaceAsync();
        Run(LoadLikedIdsAsync); Run(LoadRepostedIdsAsync);
        var saved = await sessions.PersistAsync(connectedBrowser, connectedProfile.Id, token);
        token.ThrowIfCancellationRequested();
        await pageCoordinator.OpenAsync(preferences.StartupPage == "library" ? Page.Library : Page.Home);
        token.ThrowIfCancellationRequested();
        status.Value = saved ? UiText.Get("auth.status.saved") : UiText.Get("auth.session.temporary");
    }

    private Task LogoutAsync() => DisconnectSoundCloudAsync(forgetAccount: true);

    private async Task DisconnectSoundCloudAsync(bool forgetAccount)
    {
        if (disposed || chats.Closing) return;
        workspace.IsEnabled = false;
        workspace.IsHitTestVisible = false;
        loginView.Busy.Value = true;
        sharing.Close(true); ClosePlaylistPicker(); playlistEditor.Reset(); profileOpen.Value = queueOpen.Value = false;
        CloseTopSearch(clear: true);
        ClearLinkPreviews();
        try
        {
            CancelSeek();
            login?.Cancel(); navigation.CancelLoad(); playbackController.Stop(); likedLoading?.Cancel();
            likedTask = null;
            var browserClosed = sessions.Disconnect();
            chats.ResetChats();
            if (forgetAccount && preferences.LastTrack is { } saved && saved.AccountId == me?.Id)
            {
                preferences = preferences with { LastTrack = null };
                SaveConfiguration();
            }
            me = null;
            ClearLibraryData();
            ResetNavigationHistory();
            signedIn.Value = false;
            ResetProfileAvatar();
            profile.Value = UiText.Get("account.status.signedOut");
            current = null; isPlaying.Value = false;
            UpdateSystemMedia();
            playbackLoading.Value = false;
            RefreshLikedPlayback();
            playerVisible.Value = false;
            likedIds.Clear(); likedIdsReady = false; ResetReposts(); ResetFollowing(); UpdateLikeState();
            playbackQueue.Clear(); queueLoader.ContextChanged(); RefreshQueue();
            presence?.Clear();
            RunSync(() => player?.Stop());
            title.Value = UiText.Get("player.chooseTrack"); artist.Value = UiText.Get("player.soundcloudMusic");
            currentTime.Value = "0:00"; totalTime.Value = "0:00";
            progress.Value = 0; progress.Maximum = 1;
            timeline.Buffer.Reset();
            fullPlayer.Buffer.Reset();
            ResetMiniArtwork();
            playerBackdrop.Reset();
            page.Value = Page.Home; RefreshNavVisuals(); eyebrow.Value = UiText.Get("home.eyebrow"); heading.Value = UiText.Get("header.home");
            ReplaceTracks(new TrackPage([], null));
            status.Value = forgetAccount ? UiText.Get("auth.logout.signedOut") :
                UiText.Get("auth.session.signInUnconfirmed");
            loginView.SetError(forgetAccount ? null : status.Value);
            await ShowLoginScreenAsync();
            await browserClosed;
            if (disposed || !forgetAccount) return;
            try { await sessions.ForgetAsync(dataPaths); }
            catch (InvalidOperationException)
            {
                if (!disposed) status.Value = UiText.Get("auth.logout.sessionRemovalFailed");
                return;
            }
            if (!disposed) status.Value = UiText.Get("auth.logout.signedOut");
        }
        finally { if (!disposed) loginView.Busy.Value = false; }
    }

    private void Poll()
    {
        Pookie.App.Platform.ImageClipboard.Pump();
        if (player == null || current == null || disposed || audioPreparing || !audioReady) return;
        RunSync(() =>
        {
            var state = player.Poll();
            PollPlaybackHistory(state.Position, state.Playing && !state.Buffering && !paused && !seekDragging && !seeking && pendingSeek == null);
            UpdateSystemMedia(state);
            // Ended is reported once; advancing also covers subsequent polls
            // while queue pagination is resolving the next track.
            if (!state.Ended && !advancing && !state.Buffering)
                presence?.Update(new(current.Title, current.Author, current.ArtworkUrl ?? current.User?.AvatarUrl, current.PermalinkUrl,
                    state.Position, state.Duration > 0 ? state.Duration : current.DurationSeconds, state.Playing && !paused, current.User?.PermalinkUrl));
            if (Window.WindowState == WindowState.Minimized)
            {
                // Keep audio, queue advancement and listening history alive.
                // Presentation catches up from the next real snapshot on restore.
                if (state.Ended && !advancing) { advancing = true; Run(() => SkipAsync(1,naturalEnd:true)); }
                return;
            }
            var seekPreview = seekDragging || pendingSeek != null || seeking;
            if (!seekPreview)
            {
                playbackLoading.Value = state.Buffering;
                timeline.Update(state, state.Duration > 0 ? state.Duration : current.DurationSeconds, paused);
                currentTime.Value = TrackText.FormatTime(state.Position);
                RefreshPlaybackPosition(state.Position);
                lyricPanel.Tick(state.Position, state.Playing && !state.Buffering);
            }
            totalTime.Value = TrackText.FormatTime(progress.Maximum);
            if (!seekPreview && (state.BufferedEnd > 0 || !state.Buffering))
            {
                timeline.Buffer.SetBuffer(state.BufferedStart, state.BufferedEnd, progress.Maximum);
                fullPlayer.Buffer.SetBuffer(state.BufferedStart, state.BufferedEnd, progress.Maximum);
            }
            fullPlayer.SyncTimeline();
            if (state.Ended && !advancing)
            {
                advancing = true;
                Run(async () =>
                {
                    try { await SkipAsync(1, naturalEnd: true); }
                    catch { isPlaying.Value = false; throw; }
                });
            }
        });
    }

    private async void Run(Func<Task> action)
    {
        var startedBrowser = browser;
        var startedSession = api?.Session;
        try { await action(); }
        catch (OperationCanceledException) { AppLog.For("Pookie.UI").Debug("Операция отменена"); }
        catch (SoundCloudException error) when (error.SessionRejected && signedIn.Value)
        {
            if (disposed || chats.Closing || browser != startedBrowser || api?.Session != startedSession) return;
            AppLog.For("Pookie.Session").Warning("SoundCloud не подтвердил восстановление входа");
            try { await DisconnectSoundCloudAsync(forgetAccount: false); }
            catch (OperationCanceledException) when (disposed || lifetime.IsCancellationRequested)
            { AppLog.For("Pookie.Session").Debug("Отключение сессии отменено при закрытии"); }
            catch (Exception disconnectError)
            {
                AppLog.Failure("Pookie.Session", "Не удалось отключить сессию SoundCloud", disconnectError);
                if (!disposed) status.Value = FriendlyError(disconnectError);
            }
        }
        catch (Exception error)
        {
            AppLog.Failure("Pookie.UI", "Операция не выполнена", error,
                error is SoundCloudException or HttpRequestException ? LogEventLevel.Warning : LogEventLevel.Error,
                (error as SoundCloudException)?.StatusCode);
            if (!disposed)
            {
                status.Value = FriendlyError(error);
                if (page.Value == Page.LibraryTracks) libraryState.LikesError.Value = status.Value;
                else if (NavigationRoute.IsCollectionPage(page.Value)) libraryState.Status.Value = status.Value;
                else if (page.Value == Page.UserProfile) ShowUserProfileError(status.Value);
            }
        }
    }
    private void RunSync(Action action)
    {
        try { action(); }
        catch (Exception error) { AppLog.Failure("Pookie.UI", "Операция не выполнена", error); status.Value = FriendlyError(error); }
    }
    private static string FriendlyError(Exception error) => error is SoundCloudException or InvalidOperationException ? error.Message :
        error is HttpRequestException ? UiText.Get("soundcloud.connection.networkError") : UiText.Get("common.error.retry");

    /// <inheritdoc/>
    public void Dispose()
    {
        appLifetime.Stop(ReleaseWindowResources, ReleaseServices);
    }

    internal Task FinishShutdownAsync()
    {
        Dispose();
        return appLifetime.FinishAsync(chats.Resources.Dispose, chats.Data.FlushAsync, configuration.FlushAsync,
            () => sessions.Closing, () => canvasCleanup, () => sharing.Shutdown,
            () => player?.DisposeAsync().AsTask() ?? Task.CompletedTask);
    }

    internal void CleanupIsolatedData() => appLifetime.CleanupIsolatedData();

    private Task<SoundCloudUser> RestoreSoundCloudProfileAsync(NativeBrowserSession connected, CancellationToken token) =>
        sessions.RestoreProfileAsync(connected, token);

    private Task PersistBrowserSessionAsync(NativeBrowserSession connected) =>
        sessions.PersistAsync(connected, me?.Id, lifetime.Token);

    private void AttachBrowser(NativeBrowserSession connected, bool useNativeHttp = true)
    {
        var dispatcher = Application.Current.Dispatcher;
        sessions.Attach(connected, useNativeHttp, action => dispatcher?.BeginInvoke(action),
            active => Run(() => PersistBrowserSessionAsync(active)), Notify);

        void Notify(BrowserRequestEvent message)
        {
            if (message.Kind == "blocked") status.Value = UiText.Get("soundcloud.browser.restrictedStopped");
            if (message.Kind == "checking" && message.Interactive && connected.Embedded is { } web)
                Run(() => ShowEmbeddedChallengeAsync(web));
            if (message.Kind == "checking") status.Value = message.ChallengeType == "hard_block"
                ? UiText.Get("soundcloud.browser.blockedDetails")
                : message.Interactive
                ? UiText.Get("auth.verification.sitePrompt")
                : UiText.Get("auth.verification.waiting");
            if (message.Kind == "passed") status.Value = likeBusy ? UiText.Get("auth.verification.finishingAction") : UiText.Get("auth.verification.passed");
            if (message.Kind == "challenge-error") status.Value = UiText.Get("auth.verification.displayFailed");
        }
    }

    private NativeBrowserSession CreateBrowserSession(WebSession account)
    {
        var connected = new NativeBrowserSession(account);
        connected.UseEmbedded(new EmbeddedWebWorker(Window, account));
        return connected;
    }
}
