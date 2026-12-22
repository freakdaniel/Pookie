using System.Numerics;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Resources;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySearchLinksUiAsync()
    {
        var previousSession = _runtime.Api.Session; var previousTransport = _runtime.Api.BrowserTransport;
        var previousMe = _identity.User;
        var sawSearchPage = false;
        void ObservePage() { if (_navigation.CurrentPage.Value == Page.Search) sawSearchPage = true; }
        try
        {
            var fixture = new SearchLinksFixture();
            _runtime.Api.Session = new("searchfixture", "fixture-token", "Test"); _runtime.Api.BrowserTransport = fixture;
            _identity.User = new() { Id = 42, Username = "Search fixture" }; _identity.SignedIn.Value = true;
            await _account.ShowWorkspaceAsync();
            Window.Activate();
            await WaitForLikedLayoutAsync(() => Window.IsActive && !_startupView.Splash.IsVisible && _identity.Workspace.IsVisible);
            if (OperatingSystem.IsLinux() && int.TryParse(Environment.GetEnvironmentVariable("POOKIE_SEARCH_RENDER_PASSES"), out var passes) && passes > 0)
            { await VerifySearchRenderingAsync(passes); return; }
            var playback = _playbackState.CurrentTrack?.Id; var playbackGeneration = _playbackState.PlayGeneration;
            _navigation.CurrentPage.Changed += ObservePage;
            var historyCount = _navigation.NavigationHistory.Count;
            var home = (Button)_shell.TopNavigation.Children[0];
            var library = (Button)_shell.TopNavigation.Children[2];
            var search = (Button)_shell.TopNavigation.Children[^1];

            await VerifyHeaderSelectionAsync(home);
            CaptureUiPreview("header-home-selected");
            await OpenSearchFromHeaderAsync();
            await WaitForLikedLayoutAsync(() => _shell.TopSearchInput.ActualWidth > 100);
            _shell.TopSearchInput.Focus();
            ((ITextInputClient)_shell.TopSearchInput).HandleTextInput(new("https://soundcloud.com/ar"));
            ((ITextInputClient)_shell.TopSearchInput).HandleTextInput(new("tist/song"));
            if (_searchState.Query.Value != "https://soundcloud.com/artist/song")
                throw new InvalidOperationException("Pending link presentation interrupted a manually typed URL");
            _searchState.Query.Value = "";
            ((ITextInputClient)_shell.TopSearchInput).HandleTextInput(new("  https://soundcloud.com/artist/song?secret_token=s-fixture  "));
            if (!_shell.TopSearchInput.IsFocused || _searchState.Query.Value != _shell.TopSearchInput.Text)
                throw new InvalidOperationException($"Header search did not acquire focus or bind its input: focused={_shell.TopSearchInput.IsFocused}, query={_searchState.Query.Value}, text={_shell.TopSearchInput.Text}");
            if (!_shellControls.TopSearchBar.ShowsLink || _shell.TopSearchInput.Opacity != 0 || _shellControls.TopSearchBar.LinkLabel != "Ищу...")
                throw new InvalidOperationException("Pasted URL was displayed as raw text before recognition");
            await WaitForLikedLayoutAsync(() => _shellControls.TopSearchBar.LinkLabel == SearchLinksFixture.TrackTitle && !_shellControls.TopSearchBar.LinkTransitioning);
            if (_navigation.CurrentPage.Value != Page.Home || fixture.Resolutions != 1)
                throw new InvalidOperationException("URL recognition navigated before Enter or made duplicate requests");
            await WaitForLoginFrameAsync(); CaptureUiPreview("search-link-recognized", _shellControls.TopSearchBar);
            RouteSettingsKey(Key.Enter);
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Track && _track.Details.State?.Track.Id == 91 &&
                !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
            if (_playbackState.CurrentTrack?.Id != playback || _playbackState.PlayGeneration != playbackGeneration)
                throw new InvalidOperationException("Opening a track URL started playback");
            if (sawSearchPage || fixture.Resolutions != 1 || _navigation.NavigationHistory.Count != historyCount + 1)
                throw new InvalidOperationException("Enter repeated URL recognition or inserted an intermediate search page");

            _shell.OpenTopSearch(); _searchState.Query.Value = "https://soundcloud.com/artist/slow-preview";
            var oldPreview = _search.SearchLinkTask!;
            await fixture.PreviewStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            _searchState.Query.Value = "Новый запрос";
            fixture.PreviewReady.SetResult();
            try { await oldPreview; }
            catch (OperationCanceledException)
            {
                if (_searchState.Query.Value != "Новый запрос") throw;
            }
            if (_shellControls.TopSearchBar.ShowsLink || _shell.TopSearchInput.Opacity != 1 || _searchState.Query.Value != "Новый запрос")
                throw new InvalidOperationException("A stale metadata reply replaced an edited search draft");
            _shell.CloseTopSearch(clear: false);

            foreach (var (url, expectedPage, expectedKey) in new[]
            {
                ("https://www.soundcloud.com/artist", Page.UserProfile, "user:7"),
                ("https://soundcloud.com/artist/sets/list", Page.LibraryCollection, "playlist:94"),
                ("https://soundcloud.com/artist/sets/album", Page.LibraryCollection, "playlist:95"),
                ("https://soundcloud.com/discover/sets/mix", Page.LibraryCollection, "playlist:soundcloud:system-playlists:mix")
            })
            {
                _searchState.Query.Value = url; await _search.SearchAsync(SearchSection.Tracks);
                if (_navigation.CurrentPage.Value != expectedPage || _navigation.NavigationHistory[_pages.NavigationIndex].Route.Item?.Key != expectedKey)
                    throw new InvalidOperationException($"Search URL opened the wrong page: {url}");
                if (url.EndsWith("/album", StringComparison.Ordinal) && !_navigation.NavigationHistory[_pages.NavigationIndex].Route.Item!.IsAlbum)
                    throw new InvalidOperationException("Album URL lost its album type");
            }

            await _navigation.PageCoordinator.MoveAsync(-1);
            if (sawSearchPage || _navigation.CurrentPage.Value != Page.LibraryCollection || _navigation.NavigationHistory[_pages.NavigationIndex].Route.Item?.Key != "playlist:95")
                throw new InvalidOperationException("Link navigation inserted search results into history");
            await VerifyHeaderSelectionAsync(library, home);
            if (Environment.GetEnvironmentVariable("POOKIE_UI_PREVIEW") is { Length: > 0 })
            {
                MoveActionPointer(SettingsCenter(_pages.ForwardButton));
                await WaitForLikedLayoutAsync(() => _pages.ForwardButton.IsMouseOver && _pages.ForwardButton.IsEnabled);
                await Task.Delay(150, _runtime.Lifetime.Token);
                CaptureUiPreview("header-forward-hover");
            }
            _navigation.CurrentPage.Changed -= ObservePage;

            _shell.OpenTopSearch();
            _searchState.Query.Value = "https://www.soundcloud.com/artist";
            await WaitForLikedLayoutAsync(() => _shellControls.TopSearchBar.LinkLabel == "Artist");
            _shell.TopSearchInput.Focus(); RouteSettingsKey(Key.Backspace);
            if (_searchState.Query.Value.Length != 0 || _shellControls.TopSearchBar.ShowsLink || _shell.TopSearchInput.Opacity != 1)
                throw new InvalidOperationException("Backspace did not remove the entire URL chip");
            RouteSelectableTextKey(Key.Z, ModifierKeys.Control);
            await WaitForLikedLayoutAsync(() => _shellControls.TopSearchBar.LinkLabel == "Artist");
            ((ITextInputClient)_shell.TopSearchInput).HandleTextInput(new("Обычный поиск"));
            if (_shellControls.TopSearchBar.ShowsLink || _searchState.Query.Value != "Обычный поиск" || _shell.TopSearchInput.Opacity != 1)
                throw new InvalidOperationException("Typing did not replace the URL chip with ordinary text");
            _shell.CloseTopSearch(clear: false);

            _searchState.Query.Value = "Обычный поиск"; await _search.SearchAsync(SearchSection.People);
            if (_navigation.CurrentPage.Value != Page.Search || fixture.Searches != 1 || fixture.LastSearchPath != "/search/users")
                throw new InvalidOperationException("Text search no longer respects its selected section");
            await VerifyHeaderSelectionAsync(search, library);

            _searchState.Query.Value = "https://soundcloud.com/artist/slow";
            var delayed = _search.SearchAsync();
            await fixture.ResolveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await _settingsView.ShowSettingsAsync(SettingsSection.General);
            fixture.ResolveReady.SetResult(); await delayed;
            if (_navigation.CurrentPage.Value != Page.Settings) throw new InvalidOperationException("A stale URL response replaced the current page");
            await VerifyHeaderSelectionAsync(_shell.SettingsButton, search);

            _searchState.Query.Value = "https://soundcloud.com/artist/missing";
            try { await _search.SearchAsync(); throw new InvalidOperationException("Missing URL succeeded"); }
            catch (SoundCloudException error) when (error.StatusCode == 404)
            {
                if (_search.SearchLoading.Value || _navigation.NavigationHistory[_pages.NavigationIndex].Pending)
                    throw new InvalidOperationException("A failed URL left search loading");
            }
            _searchState.Query.Value = "https://soundcloud.com/artist/song"; await _search.SearchAsync();
            if (_navigation.CurrentPage.Value != Page.Track) throw new InvalidOperationException("Search did not recover after an unavailable link");
            await VerifyHeaderActivationMotionAsync();
            Console.WriteLine("SEARCH_LINKS_UI_OK: paste displays a chip, metadata resolves before Enter, direct navigation without a search frame or duplicate request, native editing/undo, profiles/playlists/albums/mixes, text search, history, stale isolation and error recovery");
        }
        catch (Exception error)
        {
            VerificationFailure = error; Environment.ExitCode = 1;
            Console.Error.WriteLine($"SEARCH_LINKS_UI_FAILED: {error}");
        }
        finally
        {
            _navigation.CurrentPage.Changed -= ObservePage;
            _runtime.Api.Session = previousSession; _runtime.Api.BrowserTransport = previousTransport; _identity.User = previousMe;
            Window.Close();
        }
    }

    private async Task VerifyHeaderSelectionAsync(Button currentButton, Button? previous = null)
    {
        bool HasSelectionFill(Button button)
        {
            var pixels = CaptureSectionButton(button);
            var filled = 0;
            for (var i = 3; i < pixels.Length; i += 4)
                if (pixels[i] == 31) filled++; // The 12% selection fill covers the whole button.
            return filled > 500;
        }

        MoveActionPointer(new Point(2, 2));
        await WaitForLikedLayoutAsync(() => _shell.TopNavigation.IsHitTestVisible && HasSelectionFill(currentButton) &&
            (previous == null || !HasSelectionFill(previous)));
    }

    private async Task OpenSearchFromHeaderAsync()
    {
        VerifyHeaderCardLayout();
        var nativeDpi = Window.Dpi;
        var setDpi = typeof(Window).GetMethod("SetDpi", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            foreach (uint dpi in new uint[] { 120, 144 })
            {
                setDpi.Invoke(Window, [dpi]); Window.PerformLayout();
                VerifyHeaderCardLayout();
            }
        }
        finally { setDpi.Invoke(Window, [nativeDpi]); Window.PerformLayout(); }
        var search = (Button)_shell.TopNavigation.Children[^1];
        if (search.FindVisualChild<TransformDecorator>() != null)
            throw new InvalidOperationException("The search icon gained a section activation animation.");
        await VerifyHeaderInkTransitionAsync(_shell.SettingsButton, ShellAppearance.Surface.Lerp(ShellAppearance.NavInk, .85), ShellAppearance.NavInk);
        await VerifyHeaderInkTransitionAsync(search, ShellAppearance.NavInk, ShellAppearance.NavHover);

        int Ink(Button button)
        {
            var pixels = CaptureSectionButton(button);
            var alpha = 0;
            for (var i = 3; i < pixels.Length; i += 4) alpha += pixels[i];
            return alpha;
        }

        MoveActionPointer(new Point(2, 2));
        await WaitForLoginFrameAsync();
        var settingsIdle = Ink(_shell.SettingsButton);
        MoveActionPointer(SettingsCenter(_shell.SettingsButton));
        await WaitForLikedLayoutAsync(() => _shell.SettingsButton.IsMouseOver && Ink(_shell.SettingsButton) > settingsIdle + 5000);
        await Task.Delay(150, _runtime.Lifetime.Token);
        CaptureUiPreview("header-settings-hover");

        var idle = Ink(search);
        var point = new Point(search.Bounds.X + search.ActualWidth / 2, search.Bounds.Y + search.ActualHeight / 2);
        MoveActionPointer(point);
        await WaitForLikedLayoutAsync(() => search.IsMouseOver && Ink(search) > idle + 15000);
        await Task.Delay(150, _runtime.Lifetime.Token);
        var hovered = Ink(search);
        CaptureUiPreview("header-navigation-hover");
        PressActionPointer(point, true);
        await WaitForLikedLayoutAsync(() => search.IsPressed && Ink(search) > hovered + 10000);
        PressActionPointer(point, false);
        await WaitForLikedLayoutAsync(() => !_shell.TopSearchMotion.IsRunning && _shellControls.TopSearchBar.Reveal == 1 && _shell.TopSearchInput.IsFocused);
        if (Math.Abs(_shellControls.TopSearchBar.ActualWidth - _shell.TopNavigation.ActualWidth) >= 1 / Window.DpiScale)
            throw new InvalidOperationException($"Search field settled at {_shellControls.TopSearchBar.ActualWidth} DIPs instead of {_shell.TopNavigation.ActualWidth}.");
        var expectedAlpha = TrackButtons.StateColor(Color.Transparent, TrackButtons.OnSurface, HeaderButton.HoverOpacity).A;
        var searchPixels = CaptureSectionButton(_shellControls.TopSearchBar);
        var flatPixels = 0;
        for (var i = 3; i < searchPixels.Length; i += 4)
            if (searchPixels[i] == expectedAlpha) flatPixels++;
        if (flatPixels < 1000)
            throw new InvalidOperationException("The header search field lost its flat state-layer fill.");
        var card = _shellControls.StartupHeader.NavigationCard.Bounds;
        var surface = ShellHeader.StateLayerBounds(_shellControls.TopSearchBar, Window.DpiScale);
        VerifyHeaderInset(card, surface, surface.X - card.X);
        VerifyHeaderInset(card, surface, card.Right - surface.Right);
        CaptureUiPreview("header-search-open");
    }

    private async Task VerifyHeaderInkTransitionAsync(Button button, Color idle, Color hover)
    {
        if (button.FindVisualChild<Image>() is not Image { Source: SimpleSvgSource source } glyph)
            throw new InvalidOperationException("The header button needs a retained tintable glyph.");
        var label = button.FindVisualChild<TextBlock>() as TextBlock;
        var outside = new Point(2, 2);
        var center = SettingsCenter(button);
        MoveActionPointer(outside);
        await WaitForLikedLayoutAsync(() => source.Tint == idle);
        var initial = CaptureSectionButton(glyph);
        var frames = new List<Color>();
        var inSync = true;
        void Sample()
        {
            if (source.Tint is not { } tint || glyph.Source != source || glyph.Opacity != 1)
            {
                inSync = false;
                return;
            }
            if (label != null)
            {
                var progress = (tint.R - idle.R) / (double)(hover.R - idle.R);
                var alpha = ShellAppearance.NavText.A + (ShellAppearance.NavTextHover.A - ShellAppearance.NavText.A) * progress;
                var foreground = label.Foreground;
                if (foreground is not { R: 255, G: 255, B: 255 } || Math.Abs(foreground.A - alpha) > 2)
                    inSync = false;
            }
            frames.Add(tint);
        }

        Window.FrameRendered += Sample;
        try
        {
            MoveActionPointer(center);
            await WaitForLikedLayoutAsync(() => source.Tint is { } tint && tint.R > idle.R && tint.R < hover.R);
            var interrupted = source.Tint;
            var middle = CaptureSectionButton(glyph);
            MoveActionPointer(outside);
            if (source.Tint != interrupted) throw new InvalidOperationException("Reversing hover snapped to a preset tint.");
            await WaitForLikedLayoutAsync(() => source.Tint == idle);
            MoveActionPointer(center);
            await WaitForLikedLayoutAsync(() => source.Tint == hover);
            var final = CaptureSectionButton(glyph);
            if (!inSync || frames.Distinct().Count(tint => tint.R > idle.R && tint.R < hover.R) < 2 ||
                frames.Any(tint => tint.R < idle.R || tint.R > hover.R) || initial.SequenceEqual(middle) || middle.SequenceEqual(final))
                throw new InvalidOperationException("The header glyph or label skipped colour frames or changed out of sync.");
            for (var i = 3; i < initial.Length; i += 4)
                if (initial[i] != middle[i] || initial[i] != final[i])
                    throw new InvalidOperationException("Tinting changed the glyph's visible coverage.");
        }
        finally
        {
            Window.FrameRendered -= Sample;
            MoveActionPointer(outside);
            await WaitForLikedLayoutAsync(() => source.Tint == idle);
        }
    }

    private async Task VerifyHeaderActivationMotionAsync()
    {
        var targets = new[] { Page.Home, Page.Feed, Page.Library, Page.Chats, Page.Settings };
        var buttons = _shell.TopNavigation.Children.OfType<Button>().Take(3).Append(_chat.Page.Inbox.Header.Button).Append(_shell.SettingsButton).ToArray();
        for (var i = 0; i < targets.Length; i++)
        {
            var button = buttons[i];
            var target = targets[i];
            if (button.FindVisualChild<TransformDecorator>() is not TransformDecorator icon || !icon.Transform.IsIdentity)
                throw new InvalidOperationException($"The {target} icon is missing its resting transform.");
            var bounds = button.Bounds;
            var resting = CaptureSectionButton(icon);
            var poses = new HashSet<Matrix3x2>();
            void Sample() { if (!icon.Transform.IsIdentity) poses.Add(icon.Transform); }
            Window.FrameRendered += Sample;
            try
            {
                RouteWaveformClick(SettingsCenter(button));
                await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == target && poses.Count >= 2 && !icon.Transform.IsIdentity);
                var moving = CaptureSectionButton(icon);
                var coverageChanged = false;
                for (var pixel = 3; pixel < resting.Length; pixel += 4)
                    if (resting[pixel] != moving[pixel]) { coverageChanged = true; break; }
                await WaitForLikedLayoutAsync(() => icon.Transform.IsIdentity);
                if (!coverageChanged || poses.Count < 3 || button.Bounds != bounds)
                    throw new InvalidOperationException($"The {target} activation did not animate the rendered icon independently of its button.");
            }
            finally { Window.FrameRendered -= Sample; }
        }
        Console.WriteLine("HEADER_ACTIVATION_MOTION_OK: home, feed, library, chats and settings animate their rendered icons in place after activation");
    }

    private sealed class SearchLinksFixture : ISoundCloudBrowserTransport
    {
        internal const string TrackTitle = "Общество — песня с очень длинным названием, которое должно обрезаться внутри строки поиска";
        private static readonly string Track = JsonSerializer.Serialize(new { kind = "track", id = 91, title = TrackTitle, duration = 120000, user = new { id = 7, username = "Artist" } });
        private const string User = """{"kind":"user","id":7,"username":"Artist"}""";
        private const string Playlist = """{"kind":"playlist","id":94,"title":"List","tracks":[],"user":{"id":7,"username":"Artist"}}""";
        private const string Album = """{"kind":"playlist","id":95,"title":"Album","is_album":true,"tracks":[],"user":{"id":7,"username":"Artist"}}""";
        private const string Mix = """{"kind":"system-playlist","id":"soundcloud:system-playlists:mix","title":"Mix","tracks":[]}""";
        internal int Searches { get; private set; }
        internal int Resolutions { get; private set; }
        internal string? LastSearchPath { get; private set; }
        internal TaskCompletionSource ResolveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ResolveReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource PreviewStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource PreviewReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<JsonDocument> GetJsonAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            var path = uri.AbsolutePath;
            if (path == "/resolve")
            {
                Resolutions++;
                var url = Uri.UnescapeDataString(uri.Query[5..]);
                if (url.EndsWith("/missing", StringComparison.Ordinal)) throw new SoundCloudException("Не найдено", 404);
                if (url.EndsWith("/slow-preview", StringComparison.Ordinal))
                { PreviewStarted.SetResult(); await PreviewReady.Task; }
                if (url.EndsWith("/slow", StringComparison.Ordinal))
                {
                    ResolveStarted.SetResult();
                    // Deliberately emulate a transport that ignores cancellation.
                    await ResolveReady.Task;
                }
                return JsonDocument.Parse(url switch
                {
                    "https://www.soundcloud.com/artist" => User,
                    "https://soundcloud.com/artist/sets/list" => Playlist,
                    "https://soundcloud.com/artist/sets/album" => Album,
                    "https://soundcloud.com/discover/sets/mix" => Mix,
                    _ => Track
                });
            }
            if (path.StartsWith("/search", StringComparison.Ordinal)) { Searches++; LastSearchPath = path; }
            return JsonDocument.Parse(path switch
            {
                "/tracks/91" => Track,
                "/users/7" => User,
                "/playlists/94" => Playlist,
                "/playlists/95" => Album,
                _ when path.StartsWith("/system-playlists/", StringComparison.Ordinal) => Mix,
                _ when path.EndsWith("/web-profiles", StringComparison.Ordinal) => "[]",
                _ => """{"collection":[],"next_href":null}"""
            });
        }

        public Task<JsonDocument> ReadTrackAsync(TrackReadRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(JsonDocument.Parse(request.Kind == "sidebar" ? """{"data":{"playlists":[],"albums":[]}}"""
                : """{"data":{"trackComments":{"comments":[],"pageInfo":{"hasNextPage":false}}}}"""));
        public Task SetLikedAsync(long userId, long trackId, bool liked, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unexpected write");
    }
}
