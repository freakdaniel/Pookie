using Pookie.Localization;
using Pookie.App.Diagnostics;
using Pookie.App.Hosting;
using Pookie.App.Playback;
using Pookie.App.Browser;
using System.Net;
using System.Text.Json;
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
#if WINDOWS
    private readonly Hosting.WindowCadence cadence;
    private readonly Hosting.TextMeasurements textMeasurements;
#endif
    // The title selector still supplies accessibility text. These rows have
    // an explicit viewport width, so measuring every title cannot change it.
    private static ItemsControl ViewportList() => new() { PookieUseViewportWidth = true };

    private readonly WidevineSetup? widevineSetup;
    private readonly bool demo;
    private readonly bool isolatedRun;
    private readonly bool requireSignIn;
    private readonly bool skipSessionRestore;
    private readonly bool signInImmediately;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? loading;
    private CancellationTokenSource? login;
    private CancellationTokenSource? playLoading;
    private readonly HttpClient http;
    private readonly SoundCloudWebClient api;
    private readonly LrcRedSearch lyricSearch;
    private readonly RegionalPlaybackPool? regionalPlayback;
    private readonly SoundCloudStreamResolver playbackResolver;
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
    private readonly List<string> demoFiles = [];
    private readonly DispatcherTimer timer;
    private readonly ListBox list;
    private readonly Slider progress;
    private readonly Image artwork;
    private readonly Image profileAvatar;
    private readonly Image profileMenuAvatar = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
    private readonly ItemsControl queueList;
    private readonly MaterialTooltipLayer tooltipLayer;
    private IAudioPlayer? player;
    private PresenceService? presence;
    private ISessionVault? vault;
    private NativeBrowserSession? browser;
    private SoundCloudHttpTransport? nativeSoundCloud;
    private (NativeBrowserSession Session, Action<BrowserRequestEvent> Handler)? browserNotifications;
    private readonly List<NativeBrowserSession> browserSessions = [];
    private Task browserClosing = Task.CompletedTask;
    private SoundCloudUser? me;
    private SoundCloudTrack? current;
    private string? nextHref;
    private bool updatingProgress;
    private bool paused;
    private bool audioPreparing;
    private bool audioReady;
    private readonly ObservableValue<bool> playbackLoading = new(false);
    private volatile bool disposed;
    private long playGeneration;
    /// <summary>Native application window that owns the player UI.</summary>
    public Window Window { get; }

    public MainWindow(AppRunOptions options, string brandFontFamily)
    {
        this.brandFontFamily = brandFontFamily;
        widevineSetup = options.RequireWidevineSetup ? options.WidevineSetupOverride ?? WidevineSetup.Default() : null;
        demo = options.Preview;
        requireSignIn = options.RequireSignIn;
        skipSessionRestore = options.SkipSessionRestore;
        signInImmediately = options.SignInImmediately;
        isolatedRun = options.IsolatedData || demo;
        enableSystemMedia = options.SystemMediaSession;
        dataPaths = new AppDataPaths(isolatedRun ? Path.Combine(Path.GetTempPath(), "pookie-ui-" + Guid.NewGuid().ToString("N")) : null);
        StartupLog.Initialize(dataPaths);
        // Reuse the previous session's JIT profile when opening the first
        // pages. The runtime compiles methods in the background. Isolated
        // previews have no subsequent launch that can reuse this file.
        if (!isolatedRun && System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported &&
            Environment.ProcessorCount > 1)
        {
            System.Runtime.ProfileOptimization.SetProfileRoot(dataPaths.Cache);
            System.Runtime.ProfileOptimization.StartProfile("Pookie.jitprofile");
        }
        StartupLog.Event("session.profile.web");
        StartupLog.Event(OperatingSystem.IsWindows() ? "platform.browser.webview2-embedded" :
            OperatingSystem.IsLinux() ? "platform.browser.webkit-embedded" : "platform.browser.wkwebview-embedded");
        configuration = new ConfigurationStore(dataPaths);
        imageDiskCache = new ImageDiskCache(dataPaths);
        _ = Task.Run(() => { try { imageDiskCache.Prune(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Failure("Pookie.Storage", "Не удалось очистить кеш обложек", error, LogEventLevel.Debug); } });
        configurationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300));
        configurationTimer.Tick += SaveConfiguration;
        RestoreConfiguration();
        ObserveConfiguration();
        SaveConfiguration();
        var handler = new HttpClientHandler { AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli };
        if (Environment.GetEnvironmentVariable("POOKIE_PROXY") is { Length: > 0 } proxy) handler.Proxy = new WebProxy(proxy);
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };

        api = new(http) { RequireSessionTransport = true };
        lyricSearch = new(http);
        regionalPlayback = RegionalPlaybackPool.FromEnvironment(enabledByDefault: !isolatedRun,
            cacheDirectory: !isolatedRun && options.AudioEnabled ? dataPaths.Cache : null);
        if (!isolatedRun && options.AudioEnabled && regionalPlayback != null)
            _ = Task.Run(() => regionalPlayback.VideoSearch.MonitorAsync(http, dataPaths.Cache));
        playbackResolver = new(api) { RegionalResolver = regionalPlayback };
        InitializePlaybackQueue();
        InitializeLyrics();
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

        list = CreateTrackList();
        queueList = CreatePlaybackQueueList();
        progress = ThinSlider().Minimum(0).Maximum(1).Value(0).OnValueChanged(QueueSeek)
            .OnMouseDown(e => { if (e.Button == MouseButton.Left) BeginSeekDrag(); })
            .OnMouseUp(e => { if (e.Button == MouseButton.Left) EndSeekDrag(); });
        seekTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(160));
        seekTimer.Tick += FlushSeek;
        artwork = Icons.View("music-notes", 48).StretchMode(Stretch.UniformToFill);
        profileAvatar = new Image().Width(30).Height(30).StretchMode(Stretch.UniformToFill);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(PlaybackPollIntervalMs));
        timer.Tick += Poll;

        Window = new Window().Title("Pookie")
            .Icon(IconSource.FromResource(typeof(MainWindow).Assembly, "Pookie.App.Assets.Branding.app-icon.ico"))
            .Resizable(DefaultWindowWidth, 840, minWidth: 1000, minHeight: 680).StartCenterScreen()
            .Padding(0).Background(Surface).StyleSheet(PopupAppearance.CreateStyles())
            .Content(Layout())
            .OnLoaded(OnWindowLoaded)
            .OnClosed(Dispose);
        tooltipLayer = new MaterialTooltipLayer(Window);
        tooltipLayer.PreparePresentation = target => ReferenceEquals(target, shareEmbedCopy) && shareDialog?.IsOpen == true && shareTab.Value == 2
            ? shareWidgetPreview.FreezeForTooltipAsync() : Task.CompletedTask;
        tooltipLayer.PresentationEnded = () =>
        { if (!tooltipLayer.IsVisible && !tooltipLayer.Preparing) shareWidgetPreview?.ResumeFromTooltip(); };
        Window.Closing += args =>
        {
            var deferral=args.GetDeferral();
            Run(async()=>{try{await FinishChatBeforeCloseAsync();}finally{deferral.Complete();}});
        };
#if WINDOWS
        cadence = new Hosting.WindowCadence(Window);
        textMeasurements = new Hosting.TextMeasurements(Window);
#endif
        WindowPresentation.FramePresented(Window) += ArrangeChatScroll;
        WindowPresentation.FramePresented(Window) += QueueChatLibraryPreviews;
        Window.FrameRendered += ObservePageScrolling;
        Window.FrameRendered += UpdateLyricsFrame;
        Window.FrameRendered += DismissUnfocusedShellMenus;
        Window.FrameRendered += ObserveChatPopups;
        Window.FrameRendered += ScheduleCardGlass;
        if (OperatingSystem.IsLinux())
        {
            Window.ClientSizeChanged += _ => ScheduleHiddenPlayerWarmup();
            WindowPresentation.PresentDirectly(Window) = PresentPlayerDirectly;
        }
        trackResizeCoalescer.Tick += EndTrackResizeCoalescing;
        WindowPresentation.HoldFrame(Window) = HoldTrackResizeFrame;
        WindowPresentation.FramePresented(Window) += TrackWindowFramePresented;
        if (OperatingSystem.IsWindows())
        {
            WindowPresentation.YieldDispatcher(null) = HoldTrackResizeFrame;
            WindowPresentation.ShareWindowText(Window);
            WindowPresentation.ClipOpacity(null) = WindowPresentation.ClipNativeOpacity;
            WindowPresentation.ClipCovered(null) = WindowPresentation.IsClipCovered;
            WindowPresentation.RetainedFrameSlack(Window) = 384;
        }
        displayRefresh = new DebouncedAction(() => Run(RefreshDisplayAsync));
        Window.NativeMessage += ObserveDisplayChange;
        Window.DpiChanged += (_, _) =>
        {
            if (OperatingSystem.IsWindows()) UpdatePageInsets();
            RefreshCompactArtworkDpi();
            displayRefresh.Schedule();
        };
        Window.ClientSizeChanged += size =>
        {
            displayRefresh.Schedule();
            if (playlistEditor?.IsOpen == true) FitPlaylistEditor(animate: false);
            if (page.Value == Page.Track)
            {
                BeginTrackResize();
            }
            UpdateLibraryCardSize(size.Width);
        };
        Window.PreviewKeyDown += e =>
        {
            if (CaptureShortcutKey(e)) return;
            if (widevineSetup != null && widevineDialog.HandleKey(e)) return;
            if (embeddedLoginDialog.HandleKey(e)) return;
            if (chatMusicDialog.HandleKey(e)) return;
            if (playlistPickerClosing) { e.Handled = true; return; }
            if (playlistEditor.IsOpen && InAppPopup.HandleKey(Window, e)) return;
            if (playlistEditor.HandleKey(e)) return;
            if (shareWidgetColorPopup?.IsOpen == true)
            {
                shareWidgetColorPopup.HandleKey(e);
                return;
            }
            if (HandleShareAccessKey(e) || HandleShareTimeKey(e) || shareDialog.HandleKey(e)) return;
            if (playlistDialog.HandleKey(e)) return;
            if (InAppPopup.HandleKey(Window, e)) return;
            if (chatVideoOpen.Value && chatVideoShowingImage && e.Key == Key.Escape)
            { e.Handled = true; CloseChatVideo(); return; }
            if (chatVideoOpen.Value && chatVideoShowingImage && e.Key == Key.Tab)
            { e.Handled = true; chatVideoClose.Focus(); return; }
            if (e.Key == Key.Escape && chatEmojiPopup.IsOpen) { e.Handled = true; CloseChatGifs(); chatInput.Focus(); return; }
            if (e.Key == Key.Escape && chatMessageMenu.IsOpen) { e.Handled = true; CloseChatMessageMenu(); chatInput.Focus(); return; }
            if (e.Key == Key.Escape && page.Value == Page.Chats && chatThreadSearchOpen) { e.Handled=true;CloseChatSearch();return; }
            if (e.Key == Key.Escape && page.Value == Page.Chats && chatColumns.DetailsOpen) { e.Handled=true;CloseChatDetails();return; }
            if (e.Key == Key.Escape && chatSelected.Count>0) { e.Handled=true;ClearChatSelection();return; }
            if (e.Key == Key.Escape && shellMenus.Any(menu => menu.Layer.IsOpen)) { e.Handled = true; CloseShellMenus(); return; }
            if (e.Key == Key.Escape && chatAttachMenu.IsOpen) { e.Handled = true; CloseChatAttachMenu(); return; }
            if (e.Key == Key.Escape && chatVideoOpen.Value) { e.Handled = true; if (chatVideoExpanded.Value) SetChatVideoExpanded(false); else CloseChatVideo(); return; }
            if (chatVideoOpen.Value && e.Key is Key.Left or Key.Right) { e.Handled = true; Run(() => NavigateChatVideoAsync(e.Key == Key.Left ? -1 : 1)); return; }
            if (chatVideoOpen.Value && e.Key == Key.Space) { e.Handled = true; if (chatVideoSession is { } video) Run(video.ToggleAsync); RevealChatVideoControls(); return; }
            if (e.Key == Key.Escape && chatGifsOpen.Value) { e.Handled = true; CloseChatGifs(); return; }
            if (e.Key == Key.Escape && playlistPickerOpen.Value) { e.Handled = true; ClosePlaylistPicker(); return; }
            if (e.Key == Key.Escape && CancelTrackCommentInput()) { e.Handled = true; return; }
            if (e.Key == Key.Escape && expandedOpen) { e.Handled = true; SetExpandedPlayer(false); return; }
            if (e.Key == Key.Escape && searching.Value) { e.Handled = true; CloseTopSearch(clear: true); }
            if (e.Modifiers != ModifierKeys.None) HandleShortcutKey(e);
        };
        InitializeShortcuts();
        InitializeChatComposer(); InitializeSearchInput();
        Window.Deactivated += () => { RefreshHomeMixMotion(); foreach (var motion in smoothScrolls.Values) motion.Stop(); CloseShellMenus(true); CloseChatGifs(); CloseChatMessageMenu(true); ResetTrackCommentPreview(); trackCommentsLoadingView.Skeleton.SetActive(false); };
        pageRefreshTimer.Tick += () => Run(RefreshVisibleDataAsync);
        Window.Activated += () =>
        {
            displayRefresh.Schedule();
            RefreshHomeMixMotion();
            foreach (var motion in smoothScrolls.Values) motion.Stop();
            Run(RefreshVisibleDataAsync);
            trackCommentsLoadingView.Skeleton.SetActive(page.Value == Page.Track && trackCommentsLoadingView.Loading);
            PollChatsIfDue();
        };
        Window.WindowStateChanged += state =>
        {
            RefreshCanvas();
            RefreshHomeMixMotion();
            if (state == WindowState.Minimized) { progressAnimation.Stop(); ResetTrackCommentPreview(); }
            if (Window.Content is UIElement content) content.InvalidateVisual();
        };
    }

    private void OnWindowLoaded()
    {
        StartupLog.Event("app.window-loaded");
        // The layout is built before Application.Create installs the UI dispatcher.
        if (!isolatedRun && regionalPlayback != null) SubscribeCanvasNetwork();
        if (OperatingSystem.IsWindows()) UpdatePageInsets();
#if WINDOWS
        if (player is WindowsPlayReadyAudioPlayer windows) windows.BeginProbe(lifetime.Token);
#endif
        if (OperatingSystem.IsLinux()) ScheduleHiddenPlayerWarmup();
        Pookie.App.Platform.LinuxDesktopIdentity.Apply(Window.Handle);
        displayRefresh.Schedule();
        if (enableSystemMedia && player != null) Run(InitializeSystemMediaAsync);
        var size = Window!.ClientSize;
        UpdateLibraryCardSize(size.Width);
        OnWindowReady();
        startupMinimumDisplay = HoldStartupSplashAsync();
        timer.Start(); clipboardTimer?.Start();
        chatTimer.Start(); pageRefreshTimer.Start();
        Run(async () =>
        {
            if (widevineSetup != null)
            {
                try { await PrepareWidevineAtStartupAsync(); }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
            }
            if (lifetime.IsCancellationRequested) return;
            try { await StartupLog.RunAsync("startup.initialize", InitializeAsync); }
            catch (SoundCloudException error) when (error.SessionRejected)
            {
                await DisconnectSoundCloudAsync(forgetAccount: false);
            }
            finally
            {
                await StartupLog.RunAsync("startup.splash-hide", HideStartupSplashAsync);
                StartupLog.Event("startup.screen-ready");
            }
            if (signedIn.Value) { Run(LoadLikedIdsAsync); Run(LoadRepostedIdsAsync); }
            OnInitialized();
            if (signInImmediately && !signedIn.Value) await LoginAsync();
        });
    }

    private async Task InitializeAsync()
    {
        status.Value = UiText.Get("auth.required.continue");
        if (skipSessionRestore) { StartupLog.Event("session.restore-skipped"); return; }
        if (demo)
        {
            heading.Value = UiText.Get("header.home");
            ReplaceTracks(new TrackPage(Enumerable.Range(1, 3).Select(i => new SoundCloudTrack
            { Id = i, Title = UiText.Format("demo.audio.trackTitle", i), Duration = 12000, User = new() { Username = "Pookie audio test" } }).ToArray(), null));
            await LoadHomeAsync();
            status.Value = UiText.Get("demo.audio.description");
            return;
        }
        try
        {
            WebSession? saved = null;
            try
            {
                vault = StartupLog.Run("session.vault-open", () => SessionVault.Open(dataPaths));
                saved = await StartupLog.RunAsync("session.vault-read", () => Task.Run(vault.Load, lifetime.Token));
            }
            catch (InvalidOperationException) { StartupLog.Event("session.restore-unavailable"); }

            StartupLog.Event(saved == null ? "session.not-found" : "session.found");
            if (saved != null)
            {
                api.Session = saved;
                var connected = CreateBrowserSession(saved);
                try
                {
                    AttachBrowser(connected);
                    var restoredProfile = await StartupLog.RunAsync("session.profile-verify", () => RestoreSoundCloudProfileAsync(connected, lifetime.Token));
                    lifetime.Token.ThrowIfCancellationRequested();
                    me = restoredProfile;
                    api.Session = connected.Account;
                    profile.Value = me.Username;
                    signedIn.Value = true;
                    StartupLog.Event("session.authenticated");
                    UpdateProfileAvatar(me);
                    Run(() => PersistBrowserSessionAsync(connected));
                }
                catch (SoundCloudException error)
                {
                    DetachBrowserNotifications(); browser = null; api.BrowserTransport = null; api.Session = null;
                    browserSessions.Remove(connected);
                    await connected.DisposeAsync();
                    status.Value = error.StatusCode switch
                    {
                        401 => UiText.Get("auth.session.restoreSignInRequired"),
                        403 or 429 => UiText.Get("auth.access.restricted"),
                        _ => UiText.Get("auth.session.verifyFailed")
                    };
                    loginError.Text = status.Value; loginError.IsVisible = true;
                }
            }
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { StartupLog.Event("session.restore-unavailable"); audioStatus.Value += UiText.Get("auth.session.memoryOnlySuffix"); }
        if (me != null)
        {
            RestoreLastPlayerTrack();
            Run(() => StartupLog.RunAsync("startup.page", () => NavigateAsync(preferences.StartupPage == "library" ? Page.Library : Page.Home)));
        }
    }

    private CancellationToken BeginLoad()
    {
        if (page.Value is Page.Home or Page.Feed) homeLoadingView.SetLoading(true);
        status.Value = UiText.Get("common.loading");
        return RenewLoadToken();
    }

    private CancellationToken RenewLoadToken()
    {
        loading?.Cancel(); loading?.Dispose();
        loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        return loading.Token;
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
        await NavigateRouteAsync(new(Page.Search, Search: search, Section: section), async generation =>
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

    private Task LikesAsync(bool showAll = false) => NavigateRouteAsync(new(showAll ? Page.LibraryTracks : Page.Library), async _ =>
    {
        eyebrow.Value = UiText.Get("library.eyebrow"); heading.Value = UiText.Get("library.myLikes");
        if (demo) { RefreshLibraryCards(); status.Value = UiText.Get("demo.library.description"); return; }
        if (me == null) { BeginLoad(); ReplaceTracks(new([], null)); RefreshLibraryCards(); status.Value = UiText.Get("auth.required.libraryProfileHint"); return; }
        var token = BeginLoad();
        SetLikesLoading(libraryLikes == null);
        if (!showAll) Run(RefreshOverviewDataAsync);
        if (libraryLikes != null) ReplaceTracks(libraryLikes);
        else ReplaceTracks(new([], null));
        RefreshLibraryCards();
        var userId = me.Id;
        long revision;
        TrackPage result;
        do
        {
            revision = confirmedLikeRevision;
            result = await api.GetLikesAsync(userId, token);
            await PrepareTrackArtworkAsync(result.Tracks, token, preview: !showAll, mode: showAll ? likesMode.Value : TrackViewMode.Cards);
            token.ThrowIfCancellationRequested();
        } while (revision != confirmedLikeRevision);
        libraryLikes = result;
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
        likedActionError.Value = "";
        var target = nextHref;
        var generation = navigationGeneration;
        var session = api.Session;
        var token = loading?.Token ?? lifetime.Token;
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
        if (!likesLoading && page.Value is (Page.Library or Page.LibraryTracks)) libraryLikes = new(tracks.ToArray(), nextHref);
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
        PresentPlayerTrack(track, ++playGeneration, prepareAudio: false);
    }

    private void PresentPlayerTrack(SoundCloudTrack track, long generation, bool prepareAudio)
    {
        if (current?.Id == track.Id && string.Equals(track.Sharing, "public", StringComparison.OrdinalIgnoreCase))
            StopCanvasPlayback();
        else StopCanvas();
        current = track;
        RefreshPlayerRepostState();
        BeginLyricsTrack(track);
        audioPreparing = prepareAudio; audioReady = false;
        paused = !prepareAudio; isPlaying.Value = playbackLoading.Value = prepareAudio;
        RefreshPlayerTimeline();
        advancing = false;
        title.Value = track.Title; artist.Value = track.Author;
        likedPlaybackPosition = 0;
        currentTime.Value = "0:00"; totalTime.Value = FormatTime(track.DurationSeconds);
        bufferedTrack.Reset();
        expandedBuffer.Reset();
        updatingProgress = true;
        try { progress.Value = 0; progress.Maximum = Math.Max(1, track.DurationSeconds); }
        finally { updatingProgress = false; }
        var fullArtwork = libraryCoverCache.GetValueOrDefault(track.Id);
        var cachedArtwork = fullArtwork ?? coverCache.GetValueOrDefault(track.Id);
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
        var generation = ++playGeneration;
        playLoading?.Cancel(); playLoading?.Dispose();
        playLoading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = playLoading.Token;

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
            // Keep the previous activity until the selected track is ready.
            var stopStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            await player.StopAsync();
            if (generation != playGeneration || disposed) return;
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: асинхронная остановка аудио {DurationMs:F1} мс",
                track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(stopStarted).TotalMilliseconds);
            AudioSource source;
            if (demo) source = new(DemoSource(track.Id), AudioTransport.File, track.DurationSeconds);
            else
            {
                var normalize = preferences.NormalizeVolume;
                (track, source) = await Task.Run(() => ResolveTrackAudioAsync(track, normalize, token), token);
                if (!preferences.NormalizeVolume && source.NormalizationGainDb != 0)
                    source = source with { NormalizationGainDb = 0 };
            }
            if (generation != playGeneration || disposed) return;
            if (source.Transport == AudioTransport.WidevineHls)
                status.Value = UiText.Get("drm.playback.preparing");
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: постоянная поправка по waveform {GainDb:F2} дБ", track.Id, source.NormalizationGainDb);
            var audioStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            await player.PlayAsync(source, token);
            if (generation != playGeneration || disposed) return;
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: подготовка аудио {DurationMs:F1} мс",
                track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(audioStarted).TotalMilliseconds);
            var readyStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            current = track;
            RefreshPlayerRepostState();
            unavailableRecommendations.Remove(track.Id);
            BeginPlaybackHistory(queueEntry);
            RefreshLyricsMetadata(track);
            playbackQueue.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Ready, track);
            RefreshQueue();
            title.Value = track.Title; artist.Value = track.Author;
            localRecent.RemoveAll(item => item.Key == "track:" + track.Id);
            localRecent.Insert(0, LibraryItem.FromTrack(track));
            if (localRecent.Count > 30) localRecent.RemoveAt(30);
            if (page.Value == Page.LibraryHistory) RenderLibrarySection();
            RefreshHomeShortcuts();
            RefreshOverviewSections();
            audioReady = true;
            RefreshCanvas();
            RememberPlayerTrack(track);
            if (trackDetailState?.Track.Id == track.Id)
            {
                RenderTrackDetailHeader();
                RenderTrackDetailComments();
            }
            // The user can pause the selected track while it is still loading.
            if (paused) player.Pause(true);
            if (!IsLibrary(page.Value))
                status.Value = demo ? UiText.Get("demo.audio.playing") : source.Transport == AudioTransport.WidevineHls
                    ? UiText.Get("playback.status.protectedStream") : UiText.Get("playback.status.fullStream");
            AppLog.For("Pookie.Playback").Debug("Трек {TrackId}: обновление готового интерфейса {DurationMs:F1} мс",
                track.Id, System.Diagnostics.Stopwatch.GetElapsedTime(readyStarted).TotalMilliseconds);
        }
        catch (Exception error)
        {
            // A superseded request must not reset the newly selected track or report its error.
            if (generation != playGeneration || disposed) return;
            playbackQueue.SetPreparation(queueEntry.EntryId, PlaybackPreparation.Failed);
            audioReady = false; isPlaying.Value = false; RefreshLikedPlayback();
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
                audioPreparing = false;
                playbackLoading.Value = false;
                if (!audioReady) presence?.Clear();
                UpdateSystemMedia();
            }
        }
    }

    private async Task<(SoundCloudTrack Track, AudioSource Source)> ResolveTrackAudioAsync(
        SoundCloudTrack track, bool normalize, CancellationToken token)
    {
        // These requests can complete synchronously from cache. Keep parsing
        // track metadata and waveform normalization away from input dispatch.
        var resolver = new WaveformGainResolver(http, dataPaths);
        var waveformUrl = track.WaveformUrl;
        var gainTask = normalize ? resolver.ResolveAsync(waveformUrl, token) : Task.FromResult(0d);
        var streamTask = playbackResolver.ResolveAsync(track.Id, token, ["progressive", "hls", "ctr-encrypted-hls"]);
        await Task.WhenAll(gainTask, streamTask);
        var resolved = await streamTask;
        if (resolved.UsedRegionalSource)
            AppLog.For("Pookie.Playback").Information("Трек {TrackId}: полный поток получен через региональный источник", track.Id);
        track = resolved.Track;
        var stream = resolved.Stream;
        var transport = stream.Protected ? AudioTransport.WidevineHls :
            stream.Protocol == "hls" ? AudioTransport.Hls : AudioTransport.Progressive;
        var gain = !normalize ? 0 : track.WaveformUrl == waveformUrl ? await gainTask : await resolver.ResolveAsync(track.WaveformUrl, token);
        return (track, new AudioSource(stream.Uri.AbsoluteUri, transport, stream.Duration)
            { LicenseAuthToken = stream.LicenseAuthToken, NormalizationGainDb = gain });
    }

    private string DemoSource(long id)
    {
        var source = DemoAudio.Create(220 + id * 110);
        demoFiles.Add(source);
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
        paused = value;
        if (audioReady) player?.Pause(paused);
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
        var oldBrowser = browser;
        DetachBrowserNotifications();
        browser = null; api.BrowserTransport = null;
        if (oldBrowser != null) await oldBrowser.DisposeAsync();
        WebSession session;
        try
        {
            SetLoginButtonState(LoginButtonState.Waiting);
            session = (WebSession)await AuthorizeEmbeddedAsync(token);
            token.ThrowIfCancellationRequested();
            SetLoginButtonState(LoginButtonState.Connecting);
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && login?.Token == token)
        { status.Value = UiText.Get("auth.connection.expired"); return; }
        var connectedBrowser = CreateBrowserSession(session);
        SoundCloudUser connectedProfile;
        try
        {
            connectedProfile = await connectedBrowser.GetMeAsync(token);
            token.ThrowIfCancellationRequested();
        }
        catch { await connectedBrowser.DisposeAsync(); throw; }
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
        var saved = false;
        if (vault != null)
        {
            await sessionWrites.WaitAsync(token);
            try { token.ThrowIfCancellationRequested(); await Task.Run(() => vault.Save(connectedBrowser.Account), token); saved = true; }
            catch (InvalidOperationException error)
            { AppLog.Failure("Pookie.Session", "Сессия не сохранена в хранилище", error, LogEventLevel.Warning); }
            finally { sessionWrites.Release(); }
        }
        token.ThrowIfCancellationRequested();
        await NavigateAsync(preferences.StartupPage == "library" ? Page.Library : Page.Home);
        token.ThrowIfCancellationRequested();
        status.Value = saved ? UiText.Get("auth.status.saved") : UiText.Get("auth.session.temporary");
    }

    private Task LogoutAsync() => DisconnectSoundCloudAsync(forgetAccount: true);

    private async Task DisconnectSoundCloudAsync(bool forgetAccount)
    {
        if (disposed || chatClosing) return;
        workspace.IsEnabled = false;
        workspace.IsHitTestVisible = false;
        loginBusy.Value = true;
        CloseShare(true); ClosePlaylistPicker(); ResetPlaylistEditor(); profileOpen.Value = queueOpen.Value = false;
        CloseTopSearch(clear: true);
        ClearLinkPreviews();
        try
        {
            CancelSeek();
            login?.Cancel(); loading?.Cancel(); playLoading?.Cancel(); likedLoading?.Cancel();
            likedTask = null;
            DetachBrowserNotifications();
            var closedBrowser = browser; browser = null; api.BrowserTransport = null;
            closedBrowser?.Dispose();
            ++playGeneration;
            ResetChats();
            if (forgetAccount && preferences.LastTrack is { } saved && saved.AccountId == me?.Id)
            {
                preferences = preferences with { LastTrack = null };
                SaveConfiguration();
            }
            api.Session = null; me = null;
            ClearLibraryData();
            ResetNavigationHistory();
            signedIn.Value = false;
            ResetProfileAvatar();
            profile.Value = UiText.Get("account.status.signedOut");
            current = null; paused = false; isPlaying.Value = false;
            UpdateSystemMedia();
            audioPreparing = audioReady = false; playbackLoading.Value = false;
            RefreshLikedPlayback();
            playerVisible.Value = false;
            likedIds.Clear(); likedIdsReady = false; ResetReposts(); ResetFollowing(); UpdateLikeState();
            playbackQueue.Clear(); queueLoader.ContextChanged(); RefreshQueue();
            presence?.Clear();
            RunSync(() => player?.Stop());
            title.Value = UiText.Get("player.chooseTrack"); artist.Value = UiText.Get("player.soundcloudMusic");
            currentTime.Value = "0:00"; totalTime.Value = "0:00";
            progress.Value = 0; progress.Maximum = 1;
            bufferedTrack.Reset();
            expandedBuffer.Reset();
            ResetMiniArtwork();
            playerBackdrop.Reset();
            page.Value = Page.Home; RefreshNavVisuals(); eyebrow.Value = UiText.Get("home.eyebrow"); heading.Value = UiText.Get("header.home");
            ReplaceTracks(new TrackPage([], null));
            status.Value = forgetAccount ? UiText.Get("auth.logout.signedOut") :
                UiText.Get("auth.session.signInUnconfirmed");
            loginError.Text = forgetAccount ? "" : status.Value;
            loginError.IsVisible = !forgetAccount;
            await ShowLoginScreenAsync();
            if (closedBrowser != null) await closedBrowser.DisposeAsync();
            if (disposed || !forgetAccount) return;
            await BrowserProfile.ClearAsync(dataPaths, lifetime.Token);
            if (disposed) return;
            if (vault != null)
            {
                await sessionWrites.WaitAsync(lifetime.Token);
                try { await Task.Run(vault.Delete, lifetime.Token); }
                catch (InvalidOperationException)
                {
                    if (!disposed) status.Value = UiText.Get("auth.logout.sessionRemovalFailed");
                    return;
                }
                finally { sessionWrites.Release(); }
            }
            if (!disposed) status.Value = UiText.Get("auth.logout.signedOut");
        }
        finally { if (!disposed) loginBusy.Value = false; }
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
                updatingProgress = true;
                try { progress.Maximum = Math.Max(1, state.Duration > 0 ? state.Duration : current.DurationSeconds); }
                finally { updatingProgress = false; }
                AnimatePlaybackProgress(state);
                currentTime.Value = FormatTime(state.Position);
                RefreshPlaybackPosition(state.Position);
                TickLyrics(state.Position, state.Playing && !state.Buffering);
            }
            totalTime.Value = FormatTime(progress.Maximum);
            if (!seekPreview && (state.BufferedEnd > 0 || !state.Buffering))
            {
                bufferedTrack.SetBuffer(state.BufferedStart, state.BufferedEnd, progress.Maximum);
                expandedBuffer.SetBuffer(state.BufferedStart, state.BufferedEnd, progress.Maximum);
            }
            SyncExpandedTimeline();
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

    internal static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }
    private async void Run(Func<Task> action)
    {
        var startedBrowser = browser;
        var startedSession = api?.Session;
        try { await action(); }
        catch (OperationCanceledException) { AppLog.For("Pookie.UI").Debug("Операция отменена"); }
        catch (SoundCloudException error) when (error.SessionRejected && signedIn.Value)
        {
            if (disposed || chatClosing || browser != startedBrowser || api?.Session != startedSession) return;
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
                if (page.Value == Page.LibraryTracks) likedActionError.Value = status.Value;
                else if (IsCollectionPage(page.Value)) librarySectionStatus.Value = status.Value;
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
        if (disposed) return;
        disposed = true;
        Window.NativeMessage -= ObserveDisplayChange;
        topSearchMotion.Stop();
        embeddedLogin?.Stop();
        shortcutDialog.Close(immediate: true);
        tooltipLayer.Dispose();
        UnsubscribeCanvasNetwork();
        ClearTrackCanvas();
        ResetExpandedPlayer();
        displayRefresh.Dispose();
        pageRefreshTimer.Dispose();
        hiddenPlayerWarmup?.Dispose();
        DisposeFeed();
        DisposeUserPublicationViews(); DisposeTrackSectionViews();
        trackDetailGlass?.Dispose(); collectionGlass?.Dispose();
        ResetTrackCommentPreview(); trackCommentPreviewTimer.Dispose(); trackCommentsLoadingView.Dispose();
        if (userHeaderGlass != null) { userHeader.BackgroundChanged -= userHeaderGlass.Invalidate; userHeaderGlass.Dispose(); }
        foreach (var row in likedRows.Values) row.ReleaseRenderingResources();
        collectionWaveButtonSheen.Dispose();
        trackDescriptionLinks.Dispose(); userDescriptionLinks.Dispose(); userBioLinks.Dispose();
        descriptionFavicons?.Dispose();
        DisposeSystemMedia();
        queueLoader.Dispose();
        CloseShare(true); shareTimePopup?.Dispose(); shareAccessPopup?.Dispose(); shareWidgetColorPopup?.Dispose(); shareTimeMotion.Stop(); shareSearchTimer.Dispose(); ClosePlaylistPicker(); ResetPlaylistEditor(); DisposeLyrics(); ResetReposts(); ResetFollowing(); DisposeChats();
        DetachBrowserNotifications();
        Window.FrameRendered -= DismissUnfocusedShellMenus;
        Window.FrameRendered -= ObserveChatPopups;
        Window.FrameRendered -= ScheduleCardGlass;
#if WINDOWS
        cadence.Dispose();
        textMeasurements.Dispose();
#endif
        WindowPresentation.HoldFrame(Window) = null;
        WindowPresentation.FramePresented(Window) -= TrackWindowFramePresented;
        if (OperatingSystem.IsWindows())
        {
            WindowPresentation.TextSource(null) = null;
            WindowPresentation.ClipCovered(null) = null;
        }
        if (OperatingSystem.IsWindows()) WindowPresentation.YieldDispatcher(null) = null;
        trackResizeCoalescer.Dispose();
        Window.FrameRendered -= CompleteChatMediaLayout;
        Window.FrameRendered -= CompleteExpandedQueueLayout;
        chatMediaLayoutPending.Clear();
        likedFilterDebounce.Dispose(); collectionFilterDebounce.Dispose();
        DisposePageScrolling();
        foreach (var row in expandedQueueBlocks.Keys) row.Dispose();
        expandedQueueAnimation.Dispose();
        popupQueueAnimation.Dispose();
        expandedQueueFade.Dispose();
        if (widevineSetup != null)
        {
            widevineDialog.Close(immediate: true);
            widevineLicenseLinks.Dispose();
        }
        OnDisposed();
        loginSpinner.IsActive = false;
        CancelSeek(); seekTimer.Dispose();
        foreach (var hover in hoverReveals) hover.Dispose();
        CancelHomeChartRequest();
        homeMixCarousel?.SetMotionActive(false);
        foreach (var view in libraryLoadingViews) view.Dispose();
        searchInput?.Dispose(); windowClipboard?.Dispose(); clipboardTimer?.Dispose();
        query.Changed -= RefreshSearchLinkPreview; ClearSearchLink();
        ClearLinkPreviews();
        SaveConfiguration(); configurationTimer.Dispose();
        playbackLoading.Value = false;
        bufferedTrack.Reset();
        playerBackdrop.Reset();
        avatarLoading?.Cancel(); lifetime.Cancel(); loading?.Cancel(); login?.Cancel(); playLoading?.Cancel(); likedLoading?.Cancel();
        foreach (var session in browserSessions) session.Dispose();
        videoMusicFade.Stop();
        timer.Dispose(); player?.Dispose(); presence?.Dispose();
        // An outstanding libsecret operation may still be completing on its worker; process teardown releases it.
        regionalPlayback?.Dispose();
        http.Dispose();
    }

    internal async Task FinishShutdownAsync()
    {
        Dispose();
        // Admit every teardown before awaiting one: a failed settings write must
        // not abandon browser/audio/chat ownership or temporary-file cleanup.
        var closing = new List<Task> { FlushChatPersistenceAsync(), configuration.FlushAsync(), browserClosing, canvasCleanup };
        if (shareWidgetPreview != null) closing.Add(shareWidgetPreview.Shutdown);
        foreach (var session in browserSessions) closing.Add(session.DisposeAsync().AsTask());
        if (player != null) closing.Add(player.DisposeAsync().AsTask());
        try { await Task.WhenAll(closing).ConfigureAwait(false); }
        finally
        {
            chatNativeStarts?.Dispose(); chatNativeStarts = null;
            foreach (var file in demoFiles)
                try { File.Delete(file); }
                catch (IOException error) { AppLog.Failure("Pookie.Storage", "Не удалось удалить временное аудио", error, LogEventLevel.Debug); }
        }
    }

    internal void CleanupIsolatedData()
    {
        if (isolatedRun)
            try { Directory.Delete(dataPaths.Root, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { AppLog.Failure("Pookie.Storage", "Не удалось удалить временные данные", error, LogEventLevel.Debug); }
    }

    private async Task<SoundCloudUser> RestoreSoundCloudProfileAsync(NativeBrowserSession connected, CancellationToken token)
    {
        if (nativeSoundCloud == null) return await connected.GetMeAsync(token);
        SoundCloudUser user;
        try { user = await api.GetMeAsync(token); }
        catch (SoundCloudException error) when (error.StatusCode == 401 && !error.SessionRejected)
        {
            // The signed-in website can refresh an expired access token.
            return await connected.GetMeAsync(token);
        }
        var account = connected.Account;
        if (user.Id is not (> 0 and <= 9007199254740991) || account.VerifiedUserId is { } expected && expected != user.Id)
            throw new SoundCloudException(UiText.Get("auth.session.restoreUnconfirmed"), 401);
        if (account.VerifiedUserId == null) connected.UpdateAccount(account with { VerifiedUserId = user.Id });
        return user;
    }

    private void AttachBrowser(NativeBrowserSession connected, bool useNativeHttp = true)
    {
        DetachBrowserNotifications();
        if (browser is { } previous)
        {
            previous.Dispose(); browserSessions.Remove(previous);
            browserClosing = Task.WhenAll(browserClosing, previous.DisposeAsync().AsTask());
        }
        browser = connected;
        api.Session = connected.Account;
        browserSessions.Add(connected);
        var dispatcher = Application.Current.Dispatcher;
        if (useNativeHttp)
        {
            var transport = new SoundCloudHttpTransport(http, () => connected.Account, connected);
            transport.Observed += NativeRequestLog.Attempt;
            transport.RecoveryObserved += NativeRequestLog.Recovery;
            nativeSoundCloud = transport;
            api.Transport = transport;
            transport.SessionChanged += () => dispatcher?.BeginInvoke(() =>
            {
                if (!disposed && browser == connected) Run(() => PersistBrowserSessionAsync(connected));
            });
        }
        else api.Transport = connected;
        void Changed(BrowserRequestEvent message)
        {
            if (disposed || browser != connected || message.Kind is not
                ("session" or "protection-session" or "blocked" or "checking" or "passed" or "challenge-error")) return;
            dispatcher?.BeginInvoke(() =>
            {
                if (disposed || browser != connected) return;
                if (message.Kind is "session" or "protection-session") Run(() => PersistBrowserSessionAsync(connected));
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
            });
        }
        browserNotifications = (connected, Changed);
        connected.Changed += Changed;
    }

    private NativeBrowserSession CreateBrowserSession(WebSession account)
    {
        var connected = new NativeBrowserSession(account);
        connected.UseEmbedded(new EmbeddedWebWorker(Window, account));
        return connected;
    }

    private void DetachBrowserNotifications()
    {
        if (nativeSoundCloud is { } transport)
        {
            transport.Observed -= NativeRequestLog.Attempt;
            transport.RecoveryObserved -= NativeRequestLog.Recovery;
            transport.Dispose();
        }
        nativeSoundCloud = null;
        if (browserNotifications is not { } subscription) return;
        subscription.Session.Changed -= subscription.Handler;
        browserNotifications = null;
    }
}
