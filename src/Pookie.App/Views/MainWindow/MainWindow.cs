using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Hosting;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record WindowHooks(Action OnWindowReady, Action OnInitialized,
    Action OnStartupTransitionCompleted, Action OnDisposed);

/// <summary>Composes the controllers and native window for one application instance</summary>
internal sealed partial class MainWindow : IDisposable
{
    private readonly WindowAccount _identity;
    private readonly PageLists _lists;
    private readonly SearchPageState _searchState = new();
    private readonly LikedTrackState _likesState = new();
    private readonly TrackRowState _rowState = new();
    private readonly WindowSettings _options = new();
    private readonly PlayerControls _playerControls = new();
    private readonly WindowNavigation _navigation = new();
    private readonly ShellControls _shellControls = new();
    private readonly PlaybackSessionState _playbackState = new();
    private readonly CollectionViewState _collectionView = new();
    private readonly PlaylistDialogState _dialogsView = new();
    private readonly StartupControls _startupView = new();
    private readonly LibraryControls _libraryView = new();

    private readonly WindowRuntime _runtime;
    private readonly CanvasPresentation _canvas;
    private readonly ArtworkPresentation _artwork;
    private readonly QueuePresentation _queue;
    private readonly LibraryPresentation _library;
    private readonly SettingsPage _settingsView;
    private readonly SocialActions _social;
    private readonly PlaybackCoordinator _playback;
    private readonly LikesPage _likes;
    private readonly TrackRows _rows;
    private readonly SearchPresentation _search;
    private readonly HomePresentation _home;
    private readonly ProfilePresentation _profiles;
    private readonly CollectionPresentation _collection;
    private readonly ApplicationSettings _settings;
    private readonly FeedPresentation _feed;
    private readonly PageNavigation _pages;
    private readonly PlaylistDialogs _dialogs;
    private readonly AccountSession _account;
    private readonly TrackPageHost _track;
    private readonly PlayerPresentation _player;
    private readonly StartupPresentation _splash;
    private readonly ShellLayout _shell;
    private readonly ChatPageHost _chat;
    private readonly WindowLifecycle _lifecycle;

    /// <summary>Native application window that owns the player UI</summary>
    public Window Window => _runtime.Window;

    /// <summary>Builds and connects the application views before the host shows the window</summary>
    /// <param name="options">Startup preferences</param>
    /// <param name="brandFontFamily">Font family used for the application wordmark</param>
    public MainWindow(AppRunOptions options, string brandFontFamily)
    {
        _identity = new(options.Preview && !options.RequireSignIn);
        _lists = new(_likesState);
        var hooks = new WindowHooks(() => OnWindowReady(), () => OnInitialized(),
            () => OnStartupTransitionCompleted(), () => OnDisposed());

        // Constructors store their inputs. Later components are only called after all bindings exist.
        _runtime = CreateWindowRuntime();
        _canvas = CreateCanvasPresentation();
        _artwork = CreateArtworkPresentation();
        _queue = CreateQueuePresentation();
        _library = CreateLibraryPresentation();
        _settingsView = CreateSettingsPage();
        _social = CreateSocialActions();
        _playback = CreatePlaybackCoordinator();
        _likes = CreateLikesPage();
        _rows = CreateTrackRows();
        _search = CreateSearchPresentation();
        _home = CreateHomePresentation();
        _profiles = CreateProfilePresentation();
        _collection = CreateCollectionPresentation();
        _settings = CreateApplicationSettings();
        _feed = CreateFeedPresentation();
        _pages = CreatePageNavigation();
        _dialogs = CreatePlaylistDialogs();
        _account = CreateAccountSession();
        _track = CreateTrackPageHost();
        _player = CreatePlayerPresentation();
        _splash = CreateStartupPresentation(hooks);
        _shell = CreateShellLayout();
        _chat = new(new(
            _runtime, _identity, _rowState, _options, _playerControls, _navigation, _shellControls, _playbackState,
            _dialogsView, _libraryView, _artwork, _queue, _library, _settingsView, _social, _playback, _rows,
            _search, _profiles, _dialogs, _track, _player, _shell));
        _lifecycle = new(new(
            _runtime, _identity, _options, _playerControls, _navigation, _shellControls, _playbackState, _dialogsView,
            _startupView, _canvas, _artwork, _queue, _library, _settingsView, _social, _playback, _likes, _rows,
            _search, _home, _profiles, _collection, _settings, _feed, _pages, _dialogs, _account, _track, _player,
            _splash, _shell, _chat, hooks));

        _account.SetBrand(brandFontFamily);
        _splash.Configure(options);
        _runtime.Configure(options);
        _playback.ConfigureMedia(options);
        _runtime.Start();
        _settings.OpenStore();
        _runtime.OpenImageCache();
        _settings.CreateSaveTimer();
        _runtime.CreateHttpClient();
        _artwork.Initialize();
        _runtime.CreateApi();
        _account.Initialize();
        _pages.Initialize();
        _library.Initialize();
        _home.Initialize();
        _playback.InitializeHistory();
        _search.Initialize();
        _runtime.StartRegionalPlayback(options);
        _playback.Initialize();
        _settings.Initialize();
        _queue.InitializePlaybackQueue();
        _player.InitializeLyrics();
        _playback.InitializeAudio(options);
        var dialogs = _dialogs.Initialize();
        _shell.CreateMenus();
        _artwork.InitializeMenu();
        _chat.Initialize();
        _dialogs.InitializeSharing(dialogs);
        _rows.InitializeMenu();
        _track.Initialize();
        _rows.InitializeList();
        _queue.InitializeList();
        _player.InitializeTimeline();
        _playback.InitializeSeeking();
        _player.InitializeArtwork();
        _artwork.InitializeAvatar();
        _playback.InitializePollTimer();
        _lifecycle.InitializeStartup(options);
        _shell.BuildWindow();
        _shell.InitializeTooltips();
        _lifecycle.BindEvents();
        _chat.Page.Composer.InitializeInput();
        _shell.InitializeSearchInput();
    }

    // Shared callbacks resolve their targets when invoked. Binding directly to a later
    // controller here would read its field before the window has created it.
    private void OpenExternalUrl(string url, Action failed) => _shell.OpenExternalUrl(url, failed);
    private void RefreshNavVisuals() => _shell.RefreshNavVisuals();
    private CancellationToken BeginLoad() => _pages.BeginLoad();
    private void CopyText(string text) => _rows.CopyText(text);
    private void AttachUserLink(UIElement target, Func<SoundCloudUser?> user) =>
        _profiles.AttachUserLink(target, user);
    private void AttachTrackTitle(TextBlock title, Func<SoundCloudTrack?> track) =>
        _track.AttachTrackTitle(title, track);
    private TrackDetailController GetTrackDetails() => _track.Details;
    private Task OpenTrackAsync(SoundCloudTrack track) => _track.Details.OpenAsync(track);
    private void OpenSoundCloudPage(string? url) => _track.Details.OpenSoundCloudPage(url);
    private CompactTrackRow CreateCompactTrackRow(Action<SoundCloudTrack>? select, Color? secondary, bool queueRow,
        bool collectionRow, Action? open, bool dense, bool miniature) =>
        _rows.CreateCompactTrackRow(select, secondary, queueRow, collectionRow, open, dense, miniature);

    private WindowRuntime CreateWindowRuntime() => new(new(
        _identity, _navigation, _libraryView,
        ShowUserProfileError: message => _profiles.ShowUserProfileError(message),
        DisconnectSoundCloudAsync: forgetAccount => _account.DisconnectSoundCloudAsync(forgetAccount),
        ChatsClosing: () => _chat.Page.Session.Closing));

    private CanvasPresentation CreateCanvasPresentation() => new(new(
        _runtime, _identity, _playerControls, _navigation, _shellControls, _playbackState,
        GetTrackDetails: GetTrackDetails));

    private ArtworkPresentation CreateArtworkPresentation() => new(new(
        _runtime, _identity, _likesState, _rowState, _playerControls, _navigation, _shellControls, _playbackState,
        _collectionView, _dialogsView, _libraryView, _canvas,
        CopyText: CopyText,
        GetHomeMix: () => _home.HomeMix,
        GetTrackDetails: GetTrackDetails,
        TrackScrollInMotion: () => _track.TrackScrollInMotion(),
        GetViewer: () => _chat.Page.Viewer));

    private QueuePresentation CreateQueuePresentation() => new(new(
        _runtime, _identity, _searchState, _likesState, _rowState, _options, _playerControls, _navigation, _shellControls,
        _playbackState, _collectionView, _libraryView, _canvas,
        AllowsRecommendation: track => _playback.AllowsRecommendation(track),
        CancelSeek: () => _playback.CancelSeek(),
        FlushSeek: () => _playback.FlushSeek(),
        PlayAsync: (track, unavailableSkips) => _playback.PlayAsync(track, unavailableSkips),
        ToggleAsync: () => _playback.ToggleAsync(),
        UpdateSystemMedia: audio => _playback.UpdateSystemMedia(audio),
        RefreshLikedPlayback: () => _likes.RefreshLikedPlayback(),
        BindCompactTrackRow: (row, track, loadArtwork) => _rows.BindCompactTrackRow(row, track, loadArtwork),
        CreateCompactTrackRow: CreateCompactTrackRow,
        GetSearchPlaybackKey: () => _search.SearchPlaybackKey,
        SetChartQueue: (chart, track, filter) => _home.SetChartQueue(chart, track, filter),
        TrackScrollInMotion: () => _track.TrackScrollInMotion()));

    private LibraryPresentation CreateLibraryPresentation() => new(new(
        _runtime, _identity, _lists, _likesState, _rowState, _playerControls, _navigation, _playbackState, _dialogsView,
        _libraryView, _artwork, _queue,
        LoadFollowingAsync: () => _social.LoadFollowingAsync(),
        ResetCollectionActions: () => _social.ResetCollectionActions(),
        PlayAsync: (track, unavailableSkips) => _playback.PlayAsync(track, unavailableSkips),
        ToggleAsync: () => _playback.ToggleAsync(),
        CreateLikedGrid: tiles => _likes.CreateLikedGrid(tiles),
        IsCurrentTrack: track => _likes.IsCurrentTrack(track),
        RefreshLikedViews: () => _likes.RefreshLikedViews(),
        ShowLibraryTracks: () => _likes.ShowLibraryTracks(),
        UpdateLikedGridSize: width => _likes.UpdateLikedGridSize(width),
        CopyText: CopyText,
        ClearHome: () => _home.ClearHome(),
        CreateHomeShelfCard: (item, responsive) => _home.CreateHomeShelfCard(item, responsive),
        PlayHomeTrackAsync: (track, card) => _home.PlayHomeTrackAsync(track, card),
        AttachUserLink: AttachUserLink,
        OpenUserProfileAsync: (user, section) => _profiles.OpenUserProfileAsync(user, section),
        PlayUserTrackAsync: track => _profiles.PlayUserTrackAsync(track),
        ResetProfile: () => _profiles.ResetProfile(),
        ClearCollectionTrackViews: () => _collection.ClearCollectionTrackViews(),
        PlaylistCollectionPage: () => _collection.PlaylistCollectionPage(),
        RefreshCollectionTracks: () => _collection.RefreshCollectionTracks(),
        SetCollectionPresentation: item => _collection.SetCollectionPresentation(item),
        BeginLoad: BeginLoad,
        AttachTrackTitle: AttachTrackTitle,
        OpenTrackAsync: OpenTrackAsync,
        OpenSoundCloudPage: OpenSoundCloudPage));

    private SettingsPage CreateSettingsPage() => new(new(
        _runtime, _identity, _options, _playerControls, _navigation, _shellControls, _playbackState, _libraryView, _queue,
        CopyText: CopyText,
        SaveConfiguration: () => _settings.SaveConfiguration(),
        UpdatePreferences: update => _settings.UpdatePreferences(update),
        LogoutAsync: () => _account.LogoutAsync(),
        OpenExternalUrl: OpenExternalUrl,
        OpenIllustrationCredits: () => _shell.OpenIllustrationCredits(),
        ClearDraftsAsync: () => _chat.Page.Composer.ClearDraftsAsync(),
        ChatPreferences: () => _chat.Page.Preferences));

    private SocialActions CreateSocialActions() => new(new(
        _runtime, _identity, _likesState, _rowState, _navigation, _playbackState, _collectionView, _libraryView, _library,
        ApplyLibraryLikeAsync: (track, liked, session) => _likes.ApplyLibraryLikeAsync(track, liked, session),
        RefreshCompactTrackRow: row => _rows.RefreshCompactTrackRow(row),
        RefreshLikedRows: seconds => _rows.RefreshLikedRows(seconds),
        RefreshHomeShortcuts: () => _home.RefreshHomeShortcuts(),
        GetProfileState: () => _profiles.ProfileState,
        RefreshUserPlaylistActions: () => _profiles.RefreshUserPlaylistActions(),
        UpdateProfileFollow: (owner, artist, following) => _profiles.UpdateProfileFollow(owner, artist, following),
        UpdateProfileMembership: (userId, section, item, included) => _profiles.UpdateProfileMembership(userId, section, item, included),
        UpdateProfileRepost: (userId, item, reposted) => _profiles.UpdateProfileRepost(userId, item, reposted),
        InvalidateFollowing: () => _feed.InvalidateFollowing(),
        RefreshVisibleDataAsync: () => _pages.RefreshVisibleDataAsync(),
        InvalidatePlaylistLibrary: (playlistId, details) => _dialogs.InvalidatePlaylistLibrary(playlistId, details),
        AttachBrowser: (connected, useNativeHttp) => _account.AttachBrowser(connected, useNativeHttp),
        CreateBrowserSession: account => _account.CreateBrowserSession(account),
        GetTrackDetails: GetTrackDetails));

    private PlaybackCoordinator CreatePlaybackCoordinator() => new(new(
        _runtime, _identity, _likesState, _rowState, _options, _playerControls, _navigation, _playbackState, _canvas,
        _artwork, _queue, _library, _social,
        RefreshLikedPlayback: () => _likes.RefreshLikedPlayback(),
        RefreshPlaybackPosition: seconds => _rows.RefreshPlaybackPosition(seconds),
        InvalidateHome: () => _home.InvalidateHome(),
        RefreshHomeShortcuts: () => _home.RefreshHomeShortcuts(),
        SaveConfiguration: () => _settings.SaveConfiguration(),
        GetTrackDetails: GetTrackDetails,
        RefreshPlayerTimeline: () => _player.RefreshPlayerTimeline(),
        ShowCompactPlayerBar: () => _player.ShowCompactPlayerBar(),
        ChatsClosing: () => _chat.Page.Session.Closing,
        ViewerOpen: () => _chat.Page.Viewer.Open.Value,
        VoiceActive: () => _chat.Page.Voice.AudioActive));

    private LikesPage CreateLikesPage() => new(new(
        _runtime, _identity, _lists, _searchState, _likesState, _rowState, _navigation, _playbackState, _libraryView,
        _artwork, _queue, _library, _social, _playback,
        BindCompactTrackRow: (row, track, loadArtwork) => _rows.BindCompactTrackRow(row, track, loadArtwork),
        CreateCompactTrackRow: CreateCompactTrackRow,
        CreateLikedList: () => _rows.CreateLikedList(),
        RefreshLikedRows: seconds => _rows.RefreshLikedRows(seconds),
        ReflowRecommendations: () => _home.ReflowRecommendations(),
        RefreshHomeMixPlayback: () => _home.RefreshHomeMixPlayback(),
        AttachUserLink: AttachUserLink,
        RefreshUserProfilePlayback: () => _profiles.RefreshUserProfilePlayback(),
        GetLibraryPointerPaused: () => _collection.LibraryPointerPaused,
        BeginLoad: BeginLoad,
        CheckPageEnd: () => _pages.CheckPageEnd(),
        RefreshPaginationSkeletons: loading => _pages.RefreshPaginationSkeletons(loading),
        RestoreNavigationScroll: offset => _pages.RestoreNavigationScroll(offset),
        AttachTrackTitle: AttachTrackTitle,
        OpenTrackAsync: OpenTrackAsync,
        RefreshNavVisuals: RefreshNavVisuals));

    private TrackRows CreateTrackRows() => new(new(
        _runtime, _identity, _rowState, _playerControls, _navigation, _shellControls, _playbackState, _dialogsView,
        _artwork, _queue, _social, _playback, _likes,
        RefreshSearchPlayback: () => _search.RefreshSearchPlayback(),
        AttachUserLink: AttachUserLink,
        ConfigureScrollingWaveRow: row => _collection.ConfigureScrollingWaveRow(row),
        GetLibraryPointerPaused: () => _collection.LibraryPointerPaused,
        RefreshCollectionPlayback: () => _collection.RefreshCollectionPlayback(),
        UsesCompactHoverPause: row => _collection.UsesCompactHoverPause(row),
        OpenPlaylistPickerAsync: track => _dialogs.OpenPlaylistPickerAsync(track),
        AttachTrackTitle: AttachTrackTitle,
        RefreshTrackPlayback: () => _track.Details.RefreshPlayback(),
        RefreshTrackPosition: () => _track.Details.RefreshPosition(),
        OpenTrackFromRowAsync: (track, source) => _track.OpenTrackFromRowAsync(track, source),
        RefreshChatRows: () => _chat.Page.Music.RefreshRows(),
        RefreshChatPosition: (id, seconds) => _chat.Page.Music.RefreshPosition(id, seconds)));

    private SearchPresentation CreateSearchPresentation() => new(new(
        _runtime, _identity, _lists, _searchState, _likesState, _rowState, _options, _navigation, _shellControls,
        _playbackState, _artwork, _queue, _library, _settingsView, _likes, _rows,
        BeginLoad: BeginLoad,
        PageContentScroll: () => _pages.PageContentScroll(),
        OpenTrackAsync: OpenTrackAsync,
        ChatMusic: () => _chat.Page.Music));

    private HomePresentation CreateHomePresentation() => new(new(
        _runtime, _identity, _searchState, _likesState, _rowState, _options, _playerControls, _navigation, _shellControls,
        _playbackState, _libraryView, _artwork, _queue, _library, _social, _playback, _likes, _rows, _search,
        GetFeedFollowingRevision: () => _feed.FeedFollowingRevision));

    private ProfilePresentation CreateProfilePresentation() => new(new(
        _runtime, _identity, _lists, _rowState, _navigation, _playbackState, _dialogsView, _libraryView, _artwork, _queue,
        _library, _social, _playback, _likes, _rows, _home,
        ConfigureScrollingWaveRow: row => _collection.ConfigureScrollingWaveRow(row),
        GetFeedPlaylistActions: () => _feed.FeedPlaylistActions,
        RefreshFeedPlayback: () => _feed.RefreshFeedPlayback(),
        AttachTrackTitle: AttachTrackTitle,
        OpenExternalUrl: OpenExternalUrl,
        ScrollShellWheel: args => _shell.ScrollShellWheel(args)));

    private CollectionPresentation CreateCollectionPresentation() => new(new(
        _runtime, _identity, _lists, _rowState, _playerControls, _navigation, _shellControls, _playbackState,
        _collectionView, _dialogsView, _libraryView, _artwork, _queue, _library, _social, _playback, _likes,
        _rows, _search, _home, _profiles,
        AttachTrackTitle: AttachTrackTitle,
        OpenSoundCloudPage: OpenSoundCloudPage,
        OpenTrackFromRowAsync: (track, source) => _track.OpenTrackFromRowAsync(track, source)));

    private ApplicationSettings CreateApplicationSettings() => new(new(
        _runtime, _identity, _options, _playerControls, _navigation, _playbackState, _libraryView, _queue, _settingsView,
        _playback, _search,
        TrackComments: () => _track.Details.Comments,
        ApplyChatPreferences: before => _chat.Page.Preferences.Apply(before),
        InboxStatus: () => _chat.Page.InboxStatus,
        ThreadStatus: () => _chat.Page.ThreadStatus));

    private FeedPresentation CreateFeedPresentation() => new(new(
        _runtime, _identity, _lists, _likesState, _rowState, _navigation, _shellControls, _playbackState, _libraryView,
        _artwork, _queue, _library, _social, _playback, _likes, _rows, _home, _profiles,
        LoadNextVisiblePageAsync: () => _pages.LoadNextVisiblePageAsync()));

    private PageNavigation CreatePageNavigation() => new(new(
        _runtime, _identity, _lists, _searchState, _likesState, _rowState, _options, _playerControls, _navigation,
        _shellControls, _dialogsView, _libraryView, _canvas, _artwork, _queue, _library, _settingsView, _likes,
        _search, _home, _profiles, _collection, _feed,
        new StudioPage(_runtime, _identity, _navigation, _lists, _rows, _rowState, _profiles, OpenExternalUrl, _playbackState, _playback, _playerControls, _options),
        GetTrackDetails: GetTrackDetails,
        CloseTopSearch: clear => _shell.CloseTopSearch(clear),
        RefreshNavVisuals: RefreshNavVisuals,
        OpenChatsAsync: () => _chat.Page.Session.OpenAsync(),
        RefreshChatsAsync: () => _chat.Page.Data.RefreshAsync()));

    private PlaylistDialogs CreatePlaylistDialogs() => new(new(
        _runtime, _identity, _rowState, _navigation, _shellControls, _dialogsView, _libraryView, _artwork, _library,
        _social, _rows, _profiles, _collection, _pages,
        OpenExternalUrl: OpenExternalUrl,
        CreateShareSender: () => _chat.Page.Inbox.CreateShareSender()));

    private AccountSession CreateAccountSession() => new(new(
        _runtime, _identity, _options, _playerControls, _navigation, _shellControls, _playbackState, _dialogsView,
        _startupView, _artwork, _queue, _library, _social, _playback, _likes, _search, _settings, _pages,
        _dialogs,
        AnimateStartupAsync: (durationMs, easing, frame) => _splash.AnimateStartupAsync(durationMs, easing, frame),
        CloseTopSearch: clear => _shell.CloseTopSearch(clear),
        RefreshNavVisuals: RefreshNavVisuals,
        ChatsClosing: () => _chat.Page.Session.Closing,
        ResetChats: () => _chat.Page.Session.Reset()));

    private TrackPageHost CreateTrackPageHost() => new(new(
        _runtime, _identity, _lists, _rowState, _options, _playerControls, _navigation, _shellControls, _playbackState,
        _dialogsView, _libraryView, _canvas, _artwork, _queue, _library, _settingsView, _social, _playback,
        _likes, _rows, _home, _profiles, _collection, _dialogs,
        OpenExternalUrl: OpenExternalUrl,
        ScrollShellWheel: args => _shell.ScrollShellWheel(args)));

    private PlayerPresentation CreatePlayerPresentation() => new(new(
        _runtime, _identity, _rowState, _options, _playerControls, _navigation, _shellControls, _playbackState,
        _collectionView, _dialogsView, _canvas, _artwork, _queue, _library, _settingsView, _social, _playback,
        _rows, _search, _profiles, _dialogs, _track,
        OpenExternalUrl: OpenExternalUrl,
        ToggleCompactQueue: () => _shell.ToggleCompactQueue(),
        GetDisplayMetrics: () => _lifecycle.Display));

    private StartupPresentation CreateStartupPresentation(WindowHooks hooks) => new(new(
        _runtime, _identity, _playerControls, _shellControls, _dialogsView, _startupView, _dialogs, _account, _player,
        hooks,
        OpenExternalUrl: OpenExternalUrl));

    private ShellLayout CreateShellLayout() => new(new(
        _runtime, _identity, _searchState, _options, _playerControls, _navigation, _shellControls, _playbackState,
        _dialogsView, _libraryView, _artwork, _queue, _library, _settingsView, _social, _playback, _likes,
        _search, _home, _profiles, _collection, _feed, _pages, _dialogs, _account, _track, _player, _splash,
        GetChatPage: () => _chat.Page));

    /// <inheritdoc/>
    public void Dispose() => _lifecycle.Dispose();

    internal Task FinishShutdownAsync() => _lifecycle.FinishShutdownAsync();

    internal void CleanupIsolatedData() => _lifecycle.CleanupIsolatedData();

    partial void OnWindowReady();
    partial void OnInitialized();
    partial void OnStartupTransitionCompleted();
    partial void OnDisposed();
}
