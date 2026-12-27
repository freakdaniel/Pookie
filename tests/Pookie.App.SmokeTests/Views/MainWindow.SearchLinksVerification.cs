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
            await VerifyNavigationMotionAsync((HeaderButton)home, (HeaderButton)library);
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
            await VerifyHeaderActivationMotionAsync(fixture);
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
            var navigation = _shell.TopNavigation;
            var shared = navigation.IsAncestorOf(button);
            var pixels = CaptureSectionButton(button, shared ? navigation : null);
            var filled = 0;
            for (var i = 3; i < pixels.Length; i += 4)
                if (pixels[i] == 31) filled++; // Flat 12% selection fill.
            return filled > 500;
        }

        MoveActionPointer(new Point(2, 2));
        await WaitForLikedLayoutAsync(() => _shell.TopNavigation.IsHitTestVisible && !_shell.TopNavigation.Animating && HasSelectionFill(currentButton) &&
            (previous == null || !HasSelectionFill(previous)));
    }

    private async Task VerifyNavigationMotionAsync(HeaderButton home, HeaderButton library)
    {
        var nav = _shell.TopNavigation;
        var start = ShellHeader.StateLayerBounds(home, Window.DpiScale);
        var end = ShellHeader.StateLayerBounds(library, Window.DpiScale);
        if (nav.SelectionBounds != start) throw new InvalidOperationException("Initial navigation highlight missed Home.");
        nav.Select(library);
        if (!DesktopMotion.PrefersReducedMotion())
        {
            await WaitForLikedLayoutAsync(() => nav.SelectionBounds.X > start.X && nav.SelectionBounds.Height < start.Height);
            var midway = nav.SelectionBounds;
            CaptureUiPreview("header-selection-moving");
            await WaitForLoginFrameAsync();
            if (midway.X >= end.X)
                throw new InvalidOperationException("Navigation skipped the transition.");
            var reversal = nav.SelectionBounds;
            nav.Select(home);
            if (nav.SelectionBounds != reversal) throw new InvalidOperationException("Navigation jumped on reversal.");
            await WaitForLikedLayoutAsync(() => !nav.Animating);
            nav.Select(library);
        }
        await WaitForLikedLayoutAsync(() => !nav.Animating && nav.SelectionBounds == end);
        nav.Select(home);
        await WaitForLikedLayoutAsync(() => !nav.Animating && nav.SelectionBounds == start);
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
        await VerifyHeaderInkTransitionAsync(search, ShellAppearance.NavInk, Color.White);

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

        var idle = CaptureSectionButton(search);
        var selection = _shell.TopNavigation.SelectionBounds;
        var point = new Point(search.Bounds.X + search.ActualWidth / 2, search.Bounds.Y + search.ActualHeight / 2);
        MoveActionPointer(point);
        await WaitForLikedLayoutAsync(() => search.IsMouseOver && search.FindVisualChild<TextBlock>() is TextBlock label &&
            label.Foreground == Color.White);
        var hoverPixels = CaptureSectionButton(search);
        var addedPixels = 0;
        for (var i = 3; i < idle.Length; i += 4)
            if (idle[i] == 0 && hoverPixels[i] != 0) addedPixels++;
        if (addedPixels > 20 || _shell.TopNavigation.SelectionBounds != selection)
            throw new InvalidOperationException("Hovering an inactive tab painted a background or moved the navigation highlight.");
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
            if (button.FindVisualChild<TextBlock>() is TextBlock label)
            {
                var progress = (tint.R - idle.R) / (double)(hover.R - idle.R);
                var alpha = ShellAppearance.NavText.A + (Color.White.A - ShellAppearance.NavText.A) * progress;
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

    private async Task VerifyHeaderActivationMotionAsync(SearchLinksFixture fixture)
    {
        var targets = new[] { Page.Home, Page.Feed, Page.Library, Page.Studio, Page.Chats, Page.Settings };
        var buttons = _shell.TopNavigation.Children.OfType<Button>().Take(4).Append(_chat.Page.Inbox.Header.Button).Append(_shell.SettingsButton).ToArray();
        for (var i = 0; i < targets.Length; i++)
        {
            var button = buttons[i];
            var target = targets[i];
            if (target == Page.Studio) fixture.HoldStudio = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
            if (target == Page.Studio)
            {
                await VerifyStudioLoadingAsync(fixture);
                if (_pages.Studio.State is not { Owner.Quota.UploadSecondsLeft: 1200, Tracks.Items:
                    [{ Track: { Id: 92, Sharing: "private", PlaybackCount: 87 } }, { Track.Id: 93 }] })
                    throw new InvalidOperationException("Studio did not load the signed-in account and its tracks.");
                await WaitForLoginFrameAsync();
                CaptureUiPreview("studio");
                var originalSize = Window.WindowSize;
                var width = Window.ClientSize.Width;
                Window.WindowSize = WindowSize.Resizable(1000, 680, minWidth: 1000, minHeight: 680);
                await WaitForLikedLayoutAsync(() => Window.ClientSize.Width == 1000 && _pages.Studio.List.ActualWidth <= 1000);
                await WaitForLoginFrameAsync();
                CaptureUiPreview("studio-narrow");
                await VerifyStudioSearchAsync();
                await VerifyStudioQuotaAsync(fixture);
                await VerifyStudioDraftAsync();
                Window.WindowSize = originalSize;
                await WaitForLikedLayoutAsync(() => Window.ClientSize.Width == width && button.Bounds == bounds);
            }
        }
        Console.WriteLine("HEADER_ACTIVATION_MOTION_OK: home, feed, library, studio, chats and settings animate their rendered icons in place after activation");
    }

    private async Task VerifyStudioLoadingAsync(SearchLinksFixture fixture)
    {
        var studio = _pages.Studio;
        var metrics = studio.MetricsLoading;
        var header = studio.HeaderLoading;
        var tracks = studio.TrackLoading;
        static bool Loading(LibraryLoadingView view) => view.Loading && view.Skeleton.Running &&
            view.Skeleton.Opacity == 1 && view.Root.Children[0] is FrameworkElement { Opacity: 0, IsHitTestVisible: false };
        static bool Fading(LibraryLoadingView view) => !view.Loading && view.Skeleton.IsVisible &&
            view.Skeleton.Opacity is > 0 and < 1 && view.Root.Children[0] is FrameworkElement { Opacity: > 0 and < 1 };
        static bool Ready(LibraryLoadingView view) => !view.Skeleton.IsVisible && !view.Skeleton.Running &&
            view.Root.Children[0] is FrameworkElement { Opacity: 1, IsHitTestVisible: true };
        await WaitForLikedLayoutAsync(() => Loading(metrics) && Loading(header) && Loading(tracks));
        CaptureUiPreview("studio-loading");
        var top = tracks.Skeleton.Bounds.Y;
        var toolbar = header.Skeleton.Bounds;
        var tableFaded = false;
        var metricsFaded = false;
        void Sample()
        {
            tableFaded |= Fading(header) && Fading(tracks) && Loading(metrics);
            metricsFaded |= Fading(metrics) && Ready(header) && Ready(tracks);
        }
        Window.FrameRendered += Sample;
        try
        {
            fixture.HoldStudio!.SetResult();
            await WaitForLikedLayoutAsync(() => !_navigation.History.Current.Pending && studio.State is { Tracks.NextHref: null } &&
                Ready(header) && Ready(tracks));
            if (!Loading(metrics)) throw new InvalidOperationException("Studio revealed empty totals before analytics arrived.");
            CaptureUiPreview("studio-loading-metrics");
            fixture.InsightsReady.SetResult();
            await WaitForLikedLayoutAsync(() => studio.State?.Insights == new ArtistInsights(52, 0, 2, 2) && Ready(metrics));
        }
        finally { Window.FrameRendered -= Sample; }
        if (!tableFaded || !metricsFaded || Math.Abs(top - studio.List.Bounds.Y) > 1 || header.Root.Bounds != toolbar)
            throw new InvalidOperationException("Studio did not crossfade its toolbar, tracks and delayed metrics in place.");
        Console.WriteLine("STUDIO_LOADING_OK: toolbar and tracks crossfade together, delayed metrics reveal independently and all shimmer stops");
    }

    private async Task VerifyStudioSearchAsync()
    {
        var studio = _pages.Studio;
        var search = studio.Search;
        var top = studio.List.Bounds.Y;
        var slot = search.Bounds;
        var upload = studio.DraftButton.Bounds;
        if (search.Trigger.Bounds.Right > studio.QuotaButton.Bounds.X || upload.Right > slot.Right + 1)
            throw new InvalidOperationException("Studio search does not fit beside upload.");
        RouteWaveformClick(SettingsCenter(search.Trigger));
        await WaitForLikedLayoutAsync(() => search.Reveal is > 0 and < 1);
        await WaitForLikedLayoutAsync(() => search.Reveal == 1 && search.Field.IsFocused);
        if (search.Bounds != slot || studio.List.Bounds.Y != top || search.Field.Bounds.X >= search.Trigger.Bounds.X ||
            search.Field.Bounds.Right < upload.Right - 1)
            throw new InvalidOperationException("Studio search did not expand in place.");
        CaptureUiPreview("studio-search");
        var source = _lists.PageItems[studio.List];
        ((ITextInputClient)search.Field).HandleTextInput(new("OLDER"));
        await WaitForLikedLayoutAsync(() => source.DataCount == 1);
        await WaitForLoginFrameAsync();
        CaptureUiPreview("studio-filter");
        if (studio.State?.Insights?.Plays != 52 || VisualTree.Find(studio.List, element => element is TextBlock { Text: "52" }) != null)
            throw new InvalidOperationException("Filtering tracks changed the all-time statistics.");
        search.Field.Text = "not-a-match";
        await WaitForLikedLayoutAsync(() => source.DataCount == 0 && !studio.List.IsVisible);
        search.Field.Text = "fixture";
        await WaitForLikedLayoutAsync(() => source.DataCount == 1);
        RouteSettingsKey(Key.Escape);
        await WaitForLikedLayoutAsync(() => search.Reveal == 0 && source.DataCount == 2);
        RouteWaveformClick(SettingsCenter(search.Trigger));
        await WaitForLikedLayoutAsync(() => search.Reveal == 1);
        search.Field.Text = "older";
        await WaitForLikedLayoutAsync(() => source.DataCount == 1);
        RouteWaveformClick(new(slot.Right - 10, slot.Center.Y));
        RouteWaveformClick(new(slot.X + 20, slot.Center.Y));
        if (!search.Open || !search.Field.IsFocused || search.Field.Text != "older")
            throw new InvalidOperationException("Clicking inside the search pill dismissed Studio search.");
        RouteWaveformClick(new(slot.Right + 10, slot.Center.Y));
        await WaitForLikedLayoutAsync(() => search.Reveal == 0 && !search.Open && source.DataCount == 2);
        if (studio.DraftButton.Bounds != upload || studio.List.Bounds.Y != top || studio.QuotaPopup.IsOpen)
            throw new InvalidOperationException("Closing Studio search displaced the toolbar.");
        RouteWaveformClick(SettingsCenter(search.Trigger));
        await WaitForLikedLayoutAsync(() => search.Reveal == 1);
        search.Field.Text = "older";
        await WaitForLikedLayoutAsync(() => source.DataCount == 1);
        await WaitForLoginFrameAsync();
        var result = (TextBlock)VisualTree.Find(studio.List, element => element is TextBlock { Text: "Older track" })!;
        RouteWaveformClick(SettingsCenter(result));
        await WaitForLikedLayoutAsync(() => _navigation.History.Current.Route.Track?.Id == 93 && !search.Open);
        await _navigation.PageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Studio && !studio.Refreshing && source.DataCount == 2);
        Console.WriteLine("STUDIO_SEARCH_OK: stable toolbar, input focus, title and artist filters, empty results, Esc, outside click and result navigation");
    }

    private async Task VerifyStudioQuotaAsync(SearchLinksFixture fixture)
    {
        var studio = _pages.Studio;
        if (studio.QuotaButton is not MaterialTrackButton { IsConnected: true } ||
            studio.DraftButton is not MaterialTrackButton { IsConnected: true } ||
            studio.State?.Owner.Quota?.UsedFraction != .4)
            throw new InvalidOperationException("Studio upload buttons or quota fraction were not initialized.");
        var requests = fixture.ProfileRequests;
        RouteWaveformClick(SettingsCenter(studio.QuotaButton));
        await WaitForLikedLayoutAsync(() => studio.QuotaPopup.IsOpen && studio.QuotaPopup.Reveal == 1);
        if (VisualTree.Find(studio.QuotaPopup, element => element is TextBlock { Text: "20:00" }) == null || studio.Draft != null)
            throw new InvalidOperationException("Quota button did not show remaining time independently of upload.");
        CaptureUiPreview("studio-quota");
        var hint = Pookie.Localization.UiText.Get("studio.quotaHint");
        if (VisualTree.Find(studio.QuotaPopup, element => element is Border border && TooltipHints.TextFor(border) == hint) is not Border info)
            throw new InvalidOperationException("The quota explanation is missing.");
        MoveActionPointer(SettingsCenter(info));
        var tooltip = _shellControls.TooltipLayer;
        await WaitForLikedLayoutAsync(() => tooltip.Owner == info && tooltip.IsOpen && tooltip.Reveal == 1);
        CaptureUiPreview("studio-quota-help", tooltip);
        if (VisualTree.Find(studio.QuotaPopup, element => element is Button) != null)
            throw new InvalidOperationException("The quota popup still contains a button.");
        MoveActionPointer(new Point(2, 2));
        var original = studio.DraftButton.Bounds;
        fixture.ArtistPro = true;
        fixture.InsightsFailed = true;
        await studio.RefreshIfDueAsync();
        if (fixture.ProfileRequests != requests) throw new InvalidOperationException("Fresh quota was polled again.");
        studio.Resume();
        await WaitForLikedLayoutAsync(() => !studio.Refreshing);
        await studio.RefreshIfDueAsync();
        if (fixture.ProfileRequests != requests + 1) throw new InvalidOperationException("Expected one profile refresh on Studio reentry.");
        await WaitForLikedLayoutAsync(() => !studio.Refreshing && !studio.QuotaButton.IsVisible &&
            !studio.QuotaPopup.IsVisible && studio.DraftButton.Bounds.X < original.X);
        if (studio.DraftButton is not MaterialTrackButton { IsConnected: false, IsEnabled: true } ||
            Math.Abs(studio.DraftButton.Bounds.X - studio.Search.Trigger.Bounds.Right - 6) > 1)
            throw new InvalidOperationException("Artist Pro left a split upload button or a vacant quota slot.");
        CaptureUiPreview("studio-artist-pro");
        if (studio.State?.Insights != new ArtistInsights(52, 0, 2, 2))
            throw new InvalidOperationException("An analytics failure discarded the cached totals.");
        fixture.InsightsFailed = false;
        fixture.ArtistPro = false;
        studio.Resume();
        await WaitForLikedLayoutAsync(() => !studio.Refreshing && studio.QuotaButton.IsVisible && studio.DraftButton.Bounds == original);
        if (studio.DraftButton is not MaterialTrackButton { IsConnected: true })
            throw new InvalidOperationException("Returning to a limited plan did not restore the split button.");
        Console.WriteLine("STUDIO_QUOTA_OK: remaining time popup, Artist Pro without quota, limited plan restored");
        await VerifyStudioRefreshAsync(fixture);
    }

    private async Task VerifyStudioRefreshAsync(SearchLinksFixture fixture)
    {
        var studio = _pages.Studio;
        var top = studio.List.Bounds.Y;
        var cached = studio.State;
        await _navigation.PageCoordinator.MoveAsync(-1);
        fixture.HoldStudio = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.UpdatedStudio = true;
        await _navigation.PageCoordinator.MoveAsync(1);
        await WaitForLoginFrameAsync();
        if (!studio.Refreshing || studio.TrackLoading.Skeleton.IsVisible || studio.HeaderLoading.Skeleton.IsVisible ||
            studio.MetricsLoading.Skeleton.IsVisible || studio.List.Bounds.Y != top ||
            !ReferenceEquals(cached, studio.State) || _navigation.History.Current.Pending)
            throw new InvalidOperationException("Returning to Studio displaced the existing track list.");

        bool FadingRow() => VisualTree.Find(studio.List, element =>
            element is LibraryItemMotion { TrackId: 96, Opacity: > 0 and < 1 }) != null;
        bool MovingRow() => VisualTree.Find(studio.List, element =>
            element is LibraryItemMotion { TrackId: 92, Moving: true }) != null;
        bool Counting() => VisualTree.Find(studio.List, element => element is TextBlock text &&
            int.TryParse(text.Text, out var value) && value is > 87 and < 187) != null;
        var faded = false;
        var moved = false;
        var counted = false;
        var displaced = false;
        void Sample()
        {
            faded |= FadingRow();
            moved |= MovingRow();
            counted |= Counting();
            displaced |= studio.TrackLoading.Skeleton.IsVisible || studio.HeaderLoading.Skeleton.IsVisible ||
                studio.MetricsLoading.Skeleton.IsVisible || studio.List.Bounds.Y != top || studio.State?.Tracks.Items.Length < 2;
        }
        Window.FrameRendered += Sample;
        try
        {
            fixture.HoldStudio.SetResult();
            await WaitForLikedLayoutAsync(() => !studio.Refreshing &&
                VisualTree.Find(studio.List, element => element is LibraryItemMotion { TrackId: 96, Opacity: 1 }) != null &&
                !MovingRow() && !Counting() && VisualTree.Find(studio.List, element => element is TextBlock { Text: "187" }) != null);
        }
        finally { Window.FrameRendered -= Sample; }
        if (!faded || !moved || !counted || displaced || studio.State?.Tracks.Items is not
            [{ Track.Id: 96 }, { Track.Id: 92 }, { Track.Id: 93 }])
            throw new InvalidOperationException($"Studio update failed: faded={faded}, moved={moved}, counted={counted}, displaced={displaced}.");
        if (studio.State?.Insights != new ArtistInsights(72, 1, 10, 4))
            throw new InvalidOperationException("Studio did not refresh the account totals.");
        var updated = studio.State;
        await studio.RefreshIfDueAsync();
        if (!ReferenceEquals(updated, studio.State)) throw new InvalidOperationException("Studio refreshed before its next tick.");
        await studio.OpenAsync();
        await WaitForLikedLayoutAsync(() => !studio.Refreshing);
        await WaitForLoginFrameAsync();
        if (FadingRow() || MovingRow() || Counting() || studio.TrackLoading.Skeleton.IsVisible || studio.State?.Tracks.Items.Length != 3)
            throw new InvalidOperationException("An unchanged Studio response restarted the transition.");
        CaptureUiPreview("studio-updated");
        Console.WriteLine("STUDIO_REFRESH_OK: cached history, stable pagination, new row fade, counter tween and unchanged response");
    }

    private async Task VerifyStudioDraftAsync()
    {
        var studio = _pages.Studio;
        var path = Path.Combine(_runtime.DataPaths.Root, "Новый трек.wav");
        // Silent, one-second mono fixture. Exercise the real metadata reader without a system file dialog.
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write("RIFF"u8); writer.Write(16036); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(8000);
            writer.Write(16000); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(16000); writer.Write(new byte[16000]);
        }
        var second = Path.Combine(_runtime.DataPaths.Root, "Sunrise.wav");
        File.Copy(path, second);
        try { await VerifyDraftEditingAsync(studio, path, second); }
        finally { File.Delete(path); File.Delete(second); }
    }

    private async Task VerifyStudioDetailsAsync(StudioDraft draft)
    {
        var details = (StudioDetails)VisualTree.Find(draft.Scroll, e => e is StudioDetails)!;
        var header = details.Header;
        var scroll = _shellControls.ShellScroll;
        var mode = draft.Release.Multiple ? "release" : "single";
        Point Center() => header.TranslatePoint(new(header.ActualWidth / 2, header.ActualHeight / 2), Window);
        async Task Bottom()
        {
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
            scroll.SetScrollOffsets(0, SmoothScroll.Maximum(scroll));
            await WaitForLoginFrameAsync();
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
            await WaitForLoginFrameAsync();
        }

        await Bottom();
        MoveActionPointer(Center());
        await Task.Delay(260);
        CaptureUiPreview("studio-" + mode + "-hover");
        var closed = details.ActualHeight;
        var startY = Center().Y;
        var width = draft.Description.ActualWidth;
        RouteWaveformClick(Center());
        await WaitForLikedLayoutAsync(() => details.Progress == 1);
        if (Math.Abs(Center().Y - startY) > 1)
            throw new InvalidOperationException("Opening Studio details moved its header.");
        await Bottom();
        CaptureUiPreview("studio-" + mode + "-details");
        var open = details.ActualHeight;
        if (open <= closed || draft.Description.ActualWidth != width)
            throw new InvalidOperationException("Studio details failed to expand at a stable width.");
        if (draft.Release.Multiple)
        {
            var license = (PlaylistEditorChoice)VisualTree.Find(details, e => e is PlaylistEditorChoice { Value: "all-rights-reserved" })!;
            var type = (PlaylistEditorChoice)VisualTree.Find(details, e => e is PlaylistEditorChoice { Value: "ep" })!;
            if (type.Bounds.X <= license.Bounds.Right || Math.Abs(type.Bounds.Y - license.Bounds.Y) > 1)
                throw new InvalidOperationException("Release type should be next to the license.");
        }

        var frames = new List<(double Height, double Y, double Outer, double Inner)>();
        void Record() => frames.Add((details.ActualHeight, Center().Y, scroll.VerticalOffset, draft.Scroll.VerticalOffset));
        Record();
        Window.FrameRendered += Record;
        try
        {
            RouteWaveformClick(Center());
            await WaitForLikedLayoutAsync(() => details.Progress == 0 && _shellControls.ShellPageScroll.IsReady);
            await WaitForLoginFrameAsync();
        }
        finally { Window.FrameRendered -= Record; }
        if (Math.Abs(details.ActualHeight - closed) > 1 || scroll.VerticalOffset > SmoothScroll.Maximum(scroll) + 1)
            throw new InvalidOperationException("Collapsing Studio details left extra space.");
        for (var i = 1; i < frames.Count; i++)
        {
            var delta = frames[i - 1].Height - frames[i].Height;
            var scrollDelta = frames[i].Y - frames[i - 1].Y;
            if (delta < -1 || scrollDelta < -1 || scrollDelta > delta + 2)
                throw new InvalidOperationException($"Studio details jumped during collapse: {string.Join(", ", frames)}");
        }
        Console.WriteLine($"STUDIO_DETAILS_OK: {mode}, {frames.Count} frames, {open} to {closed}, header {frames[0].Y} to {frames[^1].Y}");
        scroll.SetScrollOffsets(0, 0);
        MoveActionPointer(new Point(2, 2));
        await WaitForLoginFrameAsync();
    }

    private async Task VerifyStudioTrackDialogAsync(StudioTrackEditor editor, StudioDraft draft)
    {
        var dialog = editor.Dialog;
        var deck = (DialogPageDeck)VisualTree.Find(dialog, e => e is DialogPageDeck)!;
        var outer = _shellControls.ShellScroll.VerticalOffset;
        var bounds = dialog.SurfaceBounds;
        var tabs = editor.Tabs.Bounds;
        var closeVersion = dialog.CloseBackdropVersion;
        if (!dialog.HasCloseBlur) throw new InvalidOperationException("Studio close button has no glass sample.");
        if (!dialog.IsOpen || Math.Abs(bounds.Center.X - dialog.Bounds.Center.X) > 1 ||
            Math.Abs(bounds.Center.Y - dialog.Bounds.Center.Y) > 1 || bounds.Width > PlaylistEditorFrame.PreferredWidth ||
            bounds.Height > dialog.Bounds.Height - 31 || deck.SelectedIndex != 0 || editor.Done.IsVisible || editor.Done.IsEnabled)
            throw new InvalidOperationException("The Studio track editor must open centered on Basics with no save action.");
        var artist = draft.TrackArtist!;
        var initial = artist.Text;
        artist.Text = "Guest";
        await WaitForLikedLayoutAsync(() => !editor.Animating && editor.Done.IsVisible && editor.Done.IsEnabled);
        if (editor.Done.ActualWidth != 44 || editor.Done.ActualHeight != 44 || editor.Tabs.Bounds != tabs ||
            Math.Abs(bounds.Right - editor.Done.Bounds.Right - 24) > 1 || Math.Abs(editor.Done.Bounds.Top - bounds.Top - 24) > 1)
            throw new InvalidOperationException("Studio save action moved the tabs or lost the playlist editor layout.");
        artist.Text = initial;
        await WaitForLikedLayoutAsync(() => !editor.Animating && !editor.Done.IsVisible);
        if (draft.Release.Tracks[1].Overrides.ContainsKey(StudioField.Artist))
            throw new InvalidOperationException("Reverting the artist must restore the inherited value.");
        draft.TrackTitle!.Text = "Morning Light";
        artist.Text = "Guest";
        await WaitForLikedLayoutAsync(() => !editor.Animating && editor.Done.IsVisible);
        CaptureUiPreview("studio-track-edit");
        async Task Tab(int index)
        {
            RouteWaveformClick(SettingsCenter((Button)editor.Tabs.Children[index]));
            await WaitForLikedLayoutAsync(() => deck.SelectedIndex == index && !editor.Animating);
            await WaitForLoginFrameAsync();
        }
        await Tab(1);
        var viewer = (ScrollViewer)deck.PageContent(1);
        if (dialog.SurfaceBounds.Height <= bounds.Height || !editor.Done.IsVisible || deck.ContentOverlaps)
            throw new InvalidOperationException("Release metadata did not fit its tab.");
        if (dialog.CloseBackdropVersion != closeVersion)
            throw new InvalidOperationException("Changing tabs recaptured the close button background.");
        CaptureUiPreview("studio-modal-details");
        var size = Window.WindowSize;
        Window.WindowSize = WindowSize.Resizable(1000, 380, minWidth: 1000, minHeight: 380);
        await WaitForLikedLayoutAsync(() => Window.ClientSize.Height == 380);
        await WaitForLoginFrameAsync();
        if (!dialog.HasCloseBlur) throw new InvalidOperationException("Close button lost blur after resizing.");
        CaptureUiPreview("studio-modal-small");
        await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(viewer) > 1);
        var maximum = SmoothScroll.Maximum(viewer);
        var wheel = new Point(viewer.Bounds.Right - 6, viewer.Bounds.Center.Y);
        RouteSearchTestWheel(wheel, -5);
        if (_options.Preferences.SmoothScrolling && !DesktopMotion.PrefersReducedMotion() && viewer.VerticalOffset == maximum)
            throw new InvalidOperationException("Modal jumped to the bottom without scrolling.");
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset >= maximum - 1);
        RouteSearchTestWheel(viewer.Bounds.Center, 5);
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset < 1);
        Window.WindowSize = size;
        await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(viewer) < 1);
        await VerifyShrinkingTabAsync(deck, () => RouteWaveformClick(SettingsCenter((Button)editor.Tabs.Children[0])),
            "studio-modal-shrink");
        await WaitForLikedLayoutAsync(() => deck.SelectedIndex == 0 && !editor.Animating);
        if (Math.Abs(_shellControls.ShellScroll.VerticalOffset - outer) > 1 ||
            Math.Abs(dialog.SurfaceBounds.Height - bounds.Height) > 1 || draft.TrackTitle.Text != "Morning Light")
            throw new InvalidOperationException("Changing tabs moved the draft or lost track edits.");
    }

    private async Task VerifyDraftEditingAsync(StudioPage studio, string path, string second)
    {
        await studio.PrepareDraftAsync(path);
        if (studio.Draft is not { IsPrivate: true, Title.Text: "Новый трек", Artist.Text: "Search fixture" } draft)
            throw new InvalidOperationException("Studio did not prepare a private draft from the local file.");
        await WaitForLikedLayoutAsync(() => draft.Back.ActualWidth > 0 && draft.Title.ActualWidth > 0);
        draft.Title.Text = "Night Drive";
        draft.Genre.Text = "Ambient";
        await WaitForLoginFrameAsync();
        var wave = (TrackWaveform)VisualTree.Find(draft.View, e => e is TrackWaveform)!;
        await WaitForLikedLayoutAsync(() => wave.HasSamples && wave.RevealProgress == 1);
        void CheckHeader(StudioDraft editor)
        {
            if (Math.Abs(editor.Privacy.Bounds.Top - editor.Discard.Bounds.Top) > 1 ||
                Math.Abs(editor.Privacy.Bounds.Bottom - editor.Discard.Bounds.Bottom) > 1 ||
                Math.Abs(editor.Privacy.SelectionBounds.Center.Y - editor.Back.Bounds.Center.Y) > 1)
                throw new InvalidOperationException("Draft privacy selector must match the height and center of the actions.");
            if (editor.Discard is not MaterialTrackButton { IsConnected: true, GlassAccentSurface: not null } ||
                editor.Back is not MaterialTrackButton { IsConnected: true, GlassAccentSurface: null } ||
                Math.Abs(editor.Back.Bounds.X - editor.Discard.Bounds.Right - 2) > 1 ||
                Math.Abs(editor.Back.Bounds.Y - editor.Discard.Bounds.Y) > 1)
                throw new InvalidOperationException("Draft actions must pair discard on the left with close on the right.");
            if (VisualTree.Find(editor.View, e => e is Button button &&
                TooltipHints.TextFor(button) == Pookie.Localization.UiText.Get("common.copy")) != null)
                throw new InvalidOperationException("Draft still has a copy button.");
        }
        CheckHeader(draft);
        var originalWave = wave.Bounds;
        CaptureUiPreview("studio-draft");
        await VerifyStudioDetailsAsync(draft);
        if (_runtime.IsolatedRun && _playbackState.AudioPlayer == null)
        {
            var play = (Button)VisualTree.Find(draft.View, e => e is Button button &&
                TooltipHints.TextFor(button) == Pookie.Localization.UiText.Get("playback.playPause"))!;
            if (Math.Abs(play.Bounds.X - draft.Add.Bounds.X) > 1)
                throw new InvalidOperationException("Add tracks and preview are not aligned.");
            RouteWaveformClick(SettingsCenter(play));
            await WaitForLikedLayoutAsync(() => draft.PreviewPlaying);
            await WaitForLoginFrameAsync();
            if (wave.Bounds != originalWave) throw new InvalidOperationException("Preview resized the waveform.");
            RouteWaveformClick(SettingsCenter(play));
            await WaitForLikedLayoutAsync(() => !draft.PreviewPlaying);
            RouteWaveformClick(SettingsCenter(play));
            await WaitForLikedLayoutAsync(() => draft.PreviewPlaying);
        }
        RouteWaveformClick(SettingsCenter(draft.Privacy.Public));
        if (draft.IsPrivate) throw new InvalidOperationException("Draft visibility did not change.");
        RouteWaveformClick(SettingsCenter(draft.Back));
        await WaitForLikedLayoutAsync(() => studio.DraftScroll == null && studio.DraftButton.ActualWidth > 0);
        if (draft.PreviewPlaying) throw new InvalidOperationException("Leaving the editor did not stop the preview.");
        RouteWaveformClick(SettingsCenter(studio.DraftButton));
        await WaitForLikedLayoutAsync(() => studio.DraftScroll != null && draft.Discard.ActualWidth > 0);
        if (studio.Draft != draft || draft.IsPrivate || draft.Title.Text != "Night Drive")
            throw new InvalidOperationException("Returning to the Studio draft lost local edits.");
        await studio.PrepareDraftAsync(second);
        if (draft.Release.Tracks.Count != 2 || draft.Release.Tracks[0].Title != "Night Drive" ||
            draft.Release.Get(StudioField.Genre, draft.Release.Tracks[1]) != "Ambient")
            throw new InvalidOperationException("Adding a file lost the first draft or its defaults.");
        draft.Title.Text = "After Hours";
        draft.Description.Text = "Shared description";
        var last = draft.Release.Tracks[1];
        draft.SelectType("ep");
        await WaitForLoginFrameAsync();
        await Task.Delay(280);
        CheckHeader(draft);
        CaptureUiPreview("studio-release");
        await VerifyStudioDetailsAsync(draft);
        FrameworkElement FindHint(string key, int index = 0)
        {
            int found = 0;
            return (FrameworkElement)VisualTree.Find(draft.View, element => element is FrameworkElement control &&
                TooltipHints.TextFor(control) == Pookie.Localization.UiText.Get(key) && found++ == index)!;
        }
        var rowTitle = (TextBox)VisualTree.Find(draft.Scroll, e => e is TextBox { Text: "Sunrise" })!;
        var rowPlay = (Button)VisualTree.Find(rowTitle.Parent!.Parent!, e => e is Button button &&
            TooltipHints.TextFor(button) == Pookie.Localization.UiText.Get("playback.playPause"))!;
        var rowInfo = FindHint("studio.drag", 1);
        if (Math.Abs((rowTitle.Bounds.Center.Y + rowInfo.Bounds.Center.Y) / 2 - rowPlay.Bounds.Center.Y) > 1)
            throw new InvalidOperationException($"Track text is not centered: title={rowTitle.Bounds}, info={rowInfo.Bounds}, play={rowPlay.Bounds}.");
        var modal = studio.TrackEditor.Dialog;
        void EditRow(int index) => RouteWaveformClick(SettingsCenter(FindHint("studio.editTrack", index)));
        void ClickClose() => RouteWaveformClick(SettingsCenter(studio.TrackEditor.CloseButton));
        void Escape()
        {
            Stroke(Key.Escape);
            if (modal.IsOpen) throw new InvalidOperationException("Escape left the track editor open.");
        }
        EditRow(1);
        await WaitForLikedLayoutAsync(() => modal.IsOpen && !modal.Running && draft.TrackTitle is { ActualWidth: > 0 });
        await VerifyStudioTrackDialogAsync(studio.TrackEditor, draft);
        if (rowTitle.Text != "Sunrise") throw new InvalidOperationException("Title changed before closing the modal.");
        ClickClose();
        Escape();
        await WaitForLikedLayoutAsync(() => draft.TrackTitle == null);
        if (modal.HasCloseBlur) throw new InvalidOperationException("A closed editor retained its blur sample.");
        if (!DesktopMotion.PrefersReducedMotion())
            await WaitForLikedLayoutAsync(() => rowTitle.Opacity is > 0 and < 1);
        await WaitForLikedLayoutAsync(() => rowTitle.Text == "Morning Light" && rowTitle.Opacity == 1);
        if (!draft.Scroll.IsAncestorOf(rowTitle) ||
            VisualTree.Find(draft.Scroll, e => e is TextBlock { Text: "Guest" }) == null)
            throw new InvalidOperationException("Editing rebuilt the track row or lost the artist.");
        await WaitForLoginFrameAsync();
        // Interleave dismissals while the modal is entering and leaving. A new
        // pencil click must never wait for an old animation's completion.
        EditRow(0);
        await WaitForLikedLayoutAsync(() => modal.IsOpen && modal.Reveal > 0 && draft.TrackTitle?.Text == "Night Drive");
        Escape();
        Escape();
        EditRow(1);
        await WaitForLikedLayoutAsync(() => modal.IsOpen && !modal.Running && draft.TrackTitle?.Text == "Morning Light");
        if (draft.TrackArtist?.Text != "Guest") throw new InvalidOperationException("Fast reopen lost track metadata.");
        RouteWaveformClick(new Point(20, modal.Bounds.Center.Y));
        await WaitForLikedLayoutAsync(() => !modal.IsVisible && draft.TrackTitle == null);
        EditRow(1);
        await WaitForLikedLayoutAsync(() => modal.IsOpen && modal.Reveal > 0);
        ClickClose();
        Escape();
        EditRow(1);
        await WaitForLikedLayoutAsync(() => modal.IsOpen && !modal.Running && draft.TrackTitle?.Text == "Morning Light");
        if (studio.TrackEditor.Done.IsVisible) throw new InvalidOperationException("Reopening retained stale changes.");
        draft.TrackTitle!.Text = "Morning Light!";
        await WaitForLikedLayoutAsync(() => studio.TrackEditor.Done.IsEnabled && !studio.TrackEditor.Animating);
        RouteWaveformClick(SettingsCenter(studio.TrackEditor.Done));
        await WaitForLikedLayoutAsync(() => !modal.IsVisible && draft.TrackTitle == null);
        Console.WriteLine("STUDIO_TRACK_MODAL_OK: centered, tabs, checkmark, revert, smooth scroll, X, Esc, outside, Done and rapid reopen");
        var from = SettingsCenter(FindHint("studio.drag", 1));
        var to = SettingsCenter(FindHint("studio.drag"));
        MoveActionPointer(from);
        PressActionPointer(from, true);
        RouteActionHeldPointer(to);
        PressActionPointer(to, false);
        draft.SelectType("separate");
        await WaitForLoginFrameAsync();
        CaptureUiPreview("studio-separate");
        if (draft.Release.HasRelease || draft.Release.Tracks[0].Title != "Morning Light!")
            throw new InvalidOperationException("Separate track mode or track order was lost.");
        draft.SelectType("album");
        if (draft.Title.Text != "After Hours") throw new InvalidOperationException("Switching types lost the release title.");
        await studio.PrepareFilesAsync([path], last);
        if (last.File.Path != path || last.Title != "Morning Light!") throw new InvalidOperationException("Replacing audio lost title.");
        draft.RemoveTrack(last);
        if (draft.Release.Multiple || draft.Title.Text != "Night Drive") throw new InvalidOperationException("Failed to restore single track.");
        await WaitForLoginFrameAsync();
        var trash = SettingsCenter(draft.Discard);
        RouteWaveformClick(trash);
        await WaitForLikedLayoutAsync(() => draft.DiscardPopup.Reveal == 1);
        CaptureUiPreview("studio-discard");
        if (draft.ConfirmDiscard.Bounds.Y <= draft.Discard.Bounds.Bottom || SettingsCenter(draft.Discard) != trash)
            throw new InvalidOperationException("The confirmation must open below the stationary split button.");
        RouteWaveformClick(SettingsCenter(draft.CancelDiscard));
        await WaitForLikedLayoutAsync(() => !draft.DiscardPopup.IsVisible);
        if (studio.Draft != draft) throw new InvalidOperationException("Cancel lost the draft.");
        CheckHeader(draft);
        RouteWaveformClick(SettingsCenter(draft.Discard));
        await WaitForLikedLayoutAsync(() => draft.DiscardPopup.Reveal == 1);
        RouteWaveformClick(SettingsCenter(draft.ConfirmDiscard));
        await WaitForLikedLayoutAsync(() => studio.Draft == null && studio.DraftScroll == null);
        await studio.PrepareDraftAsync(path, second, path + ".invalid");
        if (studio.Draft is not { IsPrivate: true, Release.Tracks.Count: 2 } batch)
            throw new InvalidOperationException("Multi-selection did not keep both valid tracks.");
        await WaitForLikedLayoutAsync(() => batch.Discard.ActualWidth > 0);
        if (_runtime.Api.Transport is not SearchLinksFixture fixture) throw new InvalidOperationException();
        if (VisualTree.Find(batch.View, e => e is TextBlock block &&
            (block.Text.Contains("Sunrise.wav") || block.Text.Contains("Новый трек.wav"))) != null)
            throw new InvalidOperationException("Release subtitles include local filenames.");
        RouteWaveformClick(SettingsCenter(batch.Submit));
        await WaitForLikedLayoutAsync(() => VisualTree.Find(batch.View, e => e is TextBlock { IsVisible: true } block &&
            block.Text == Pookie.Localization.UiText.Get("studio.titleRequired")) != null);
        if (fixture.UploadStarted) throw new InvalidOperationException("A release without a title was sent.");
        batch.Title.Text = "After Hours";
        batch.Artist.Text = "Lumen";
        batch.Release.Tracks[0].Title = "Night Drive";
        batch.SelectType("ep");
        RouteWaveformClick(SettingsCenter(batch.Submit));
        await WaitForLikedLayoutAsync(() => batch.Uploading && fixture.UploadStarted && batch.CancelUpload.ActualWidth > 0);
        if (batch.Submit.IsEnabled) throw new InvalidOperationException("Submit allowed a duplicate upload.");
        await WaitForLikedLayoutAsync(() => batch.Transfer.Body.Opacity == 1);
        bool ActiveRing(double fraction) => VisualTree.Find(batch.Transfer.Body, e =>
            e is StudioProgressRing { Opacity: 1 } ring && Math.Abs(ring.Fraction - fraction) < .001) != null;
        batch.Transfer.Report(new(1, 2, 68));
        await WaitForLikedLayoutAsync(() => ActiveRing(.68));
        CaptureUiPreview("studio-uploading");
        batch.Transfer.Report(new(2, 2, 40));
        if (!DesktopMotion.PrefersReducedMotion())
            await WaitForLikedLayoutAsync(() => VisualTree.Find(batch.Transfer.Body,
                e => e is StudioProgressRing { Opacity: > 0 and < 1 }) != null);
        await WaitForLikedLayoutAsync(() => ActiveRing(.40) && VisualTree.Find(batch.Transfer.Body,
            e => e is Border disk && disk.Background == TrackButtons.ConfirmedSurface) != null);
        if (VisualTree.Find(batch.Transfer.Body, e => e is TextBlock { Text: "70%" }) == null)
            throw new InvalidOperationException("The second file reset total progress.");
        CaptureUiPreview("studio-uploading-second");
        RouteWaveformClick(SettingsCenter(batch.CancelUpload));
        await WaitForLikedLayoutAsync(() => !batch.Uploading && batch.Submit.IsEnabled);
        await WaitForLoginFrameAsync();
        if (studio.Draft != batch || batch.Release.Title != "After Hours") throw new InvalidOperationException("Cancel lost the release.");
        fixture.CompleteUploads = true;
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.SaveGate = save.Task;
        RouteWaveformClick(SettingsCenter(batch.Submit));
        if (!DesktopMotion.PrefersReducedMotion())
            await WaitForLikedLayoutAsync(() => batch.CancelUpload is { IsVisible: true, IsEnabled: false, Opacity: > 0 and < 1 });
        await WaitForLikedLayoutAsync(() => !batch.CancelUpload.IsVisible);
        save.SetResult();
        fixture.SaveGate = null;
        await WaitForLikedLayoutAsync(() => batch.Uploaded);
        if (!DesktopMotion.PrefersReducedMotion())
        {
            await WaitForLikedLayoutAsync(() => batch.View.Parent is UIElement { Opacity: > 0 and < 1 }, 500);
            if (batch.Submit.IsEnabled || VisualTree.Find(batch.Transfer.Body, e => e is TextBlock block &&
                block.Text == Pookie.Localization.UiText.Get("common.done")) != null)
                throw new InvalidOperationException("Upload must transition directly to Studio without a completion screen.");
        }
        await WaitForLikedLayoutAsync(() => studio.Draft == null && studio.DraftScroll == null && studio.DraftButton.IsEnabled);
        fixture.CompleteUploads = false;
        Console.WriteLine("STUDIO_UPLOAD_OK: title, progress, duplicate protection, cancel, resume, completion and return to Studio");
        if (Environment.GetEnvironmentVariable("POOKIE_STUDIO_FIXTURES")?.Split(Path.PathSeparator) is [var firstFile, var secondFile])
        {
            await studio.PrepareDraftAsync(firstFile);
            var real = studio.Draft ?? throw new InvalidOperationException("Failed to prepare audio fixture.");
            var envelope = (TrackWaveform)VisualTree.Find(real.View, element => element is TrackWaveform)!;
            await WaitForLikedLayoutAsync(() => envelope.HasSamples && envelope.RevealProgress == 1, 15000);
            await WaitForLoginFrameAsync();
            CaptureUiPreview("studio-file");
            if (_runtime.IsolatedRun && _playbackState.AudioPlayer == null)
            {
                var bounds = envelope.Bounds;
                foreach (var progress in new[] { .07, .56 })
                {
                    RouteWaveformClick(new Point(bounds.X + bounds.Width * progress, bounds.Center.Y));
                    await WaitForLikedLayoutAsync(() => real.PreviewPlaying && envelope.Progress > progress);
                    await WaitForLoginFrameAsync();
                    if (envelope.Bounds != bounds) throw new InvalidOperationException("Seeking resized the waveform.");
                }
                CaptureUiPreview("studio-seek");
            }
            RouteWaveformClick(SettingsCenter(real.Submit));
            await WaitForLikedLayoutAsync(() => real.Uploading && real.Transfer.Body.Opacity == 1 && real.CancelUpload.ActualWidth > 0);
            real.Transfer.Report(new(1, 1, 54));
            await Task.Delay(260);
            CaptureUiPreview("studio-uploading-single");
            RouteWaveformClick(SettingsCenter(real.CancelUpload));
            await WaitForLikedLayoutAsync(() => !real.Uploading && real.Submit.IsEnabled);
            await studio.PrepareDraftAsync(secondFile);
            if (!real.Release.Multiple) throw new InvalidOperationException("Second audio fixture missing.");
            await WaitForLoginFrameAsync();
            CaptureUiPreview("studio-files");
            real.EditTrack(real.Release.Tracks[1]);
            await WaitForLikedLayoutAsync(() => modal.IsOpen && !modal.Running && VisualTree.Find(modal,
                element => element is TrackWaveform { IsVisible: true, HasSamples: true, RevealProgress: 1 }) != null, 15000);
            CaptureUiPreview("studio-file-details");
            real.CloseTrack();
            await WaitForLikedLayoutAsync(() => real.TrackTitle == null);
            RouteWaveformClick(SettingsCenter(real.Discard));
            await WaitForLikedLayoutAsync(() => real.DiscardPopup.Reveal == 1);
            RouteWaveformClick(SettingsCenter(real.ConfirmDiscard));
            await WaitForLikedLayoutAsync(() => studio.Draft == null);
        }
        Console.WriteLine("STUDIO_DRAFT_OK: single and batch metadata, editor, order, modes, partial import, replacement, privacy and discard");
    }

    private sealed class SearchLinksFixture : ISoundCloudBrowserTransport, IStudioUploadTransport
    {
        private sealed class LocalStorage : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                await request.Content!.CopyToAsync(Stream.Null, token);
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            }
        }

        private static readonly HttpClient Storage = new(new LocalStorage());
        private int policies, created;
        internal bool CompleteUploads { get; set; }
        internal Task? SaveGate { get; set; }
        internal bool UploadStarted { get; private set; }
        public StudioUpload CreateUpload(long owner) => new(this, owner, Storage);
        public async Task<JsonDocument> UploadStepAsync(long owner, StudioUploadRequest step, CancellationToken token)
        {
            if (owner != 42) throw new InvalidOperationException();
            UploadStarted = true;
            if (!CompleteUploads) await Task.Delay(Timeout.Infinite, token);
            if (step.Kind == "track" && SaveGate is { } gate) await gate.WaitAsync(token);
            return step.Kind switch
            {
                "policy" => JsonDocument.Parse($$"""{"uid":"local-{{++policies}}","url":"https://fixture.s3.amazonaws.com/upload","headers":[]}"""),
                "track" => JsonDocument.Parse($$"""{"urn":"soundcloud:tracks:{{100 + ++created}}"}"""),
                "ep" or "album" => JsonDocument.Parse("""{"urn":"soundcloud:playlists:99"}"""),
                _ => throw new InvalidOperationException()
            };
        }

        internal const string TrackTitle = "Общество — песня с очень длинным названием, которое должно обрезаться внутри строки поиска";
        private static readonly string Track = JsonSerializer.Serialize(new { kind = "track", id = 91, title = TrackTitle, duration = 120000, user = new { id = 7, username = "Artist" } });
        private const string User = """{"kind":"user","id":7,"username":"Artist"}""";
        private const string Playlist = """{"kind":"playlist","id":94,"title":"List","tracks":[],"user":{"id":7,"username":"Artist"}}""";
        private const string Album = """{"kind":"playlist","id":95,"title":"Album","is_album":true,"tracks":[],"user":{"id":7,"username":"Artist"}}""";
        private const string Mix = """{"kind":"system-playlist","id":"soundcloud:system-playlists:mix","title":"Mix","tracks":[]}""";
        internal TaskCompletionSource InsightsReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool InsightsFailed { get; set; }
        public SoundCloudTransportCapabilities Capabilities => SoundCloudTransportCapabilities.Read | SoundCloudTransportCapabilities.TrackLikes |
            SoundCloudTransportCapabilities.TrackDetails | SoundCloudTransportCapabilities.ArtistInsights;

        public async Task<JsonDocument> ReadArtistInsightsAsync(CancellationToken cancellationToken = default)
        {
            await InsightsReady.Task.WaitAsync(cancellationToken);
            if (InsightsFailed) throw new HttpRequestException("Insights fixture unavailable.");
            return JsonDocument.Parse(UpdatedStudio
                ? """{"data":{"totalsByWindow":{"plays":72,"reposts":1,"likes":10,"comments":4}}}"""
                : """{"data":{"totalsByWindow":{"plays":52,"reposts":0,"likes":2,"comments":2}}}""");
        }

        internal bool UpdatedStudio { get; set; }
        internal int ProfileRequests { get; private set; }
        internal bool ArtistPro { get; set; }
        internal TaskCompletionSource? HoldStudio { get; set; }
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
            if (path == "/me") ProfileRequests++;
            if (path == "/users/42/tracks" && HoldStudio != null) await HoldStudio.Task.WaitAsync(cancellationToken);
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
                "/me" when ArtistPro => """{"id":42,"username":"Search fixture","track_count":2,"followers_count":126,"playlist_count":3,"badges":{"pro_unlimited":true}}""",
                "/me" when UpdatedStudio => """{"id":42,"username":"Search fixture","track_count":3,"followers_count":143,"playlist_count":3,"quota":{"upload_seconds_left":900,"upload_seconds_used":1100}}""",
                "/me" => """{"id":42,"username":"Search fixture","track_count":2,"followers_count":126,"playlist_count":3,"quota":{"upload_seconds_left":1200,"upload_seconds_used":800}}""",
                "/users/42/tracks" when uri.Query.Contains("cursor=next", StringComparison.Ordinal) => """
                    {"collection":[{"kind":"track","id":92,"title":"Studio track"},{"kind":"track","id":93,"title":"Older track"}],"next_href":null}
                    """,
                "/users/42/tracks" when UpdatedStudio => """
                    {"collection":[{"kind":"track","id":96,"title":"New track","sharing":"public","user":{"id":42,"username":"Search fixture"}},
                    {"kind":"track","id":92,"title":"Studio track","user":{"id":42,"username":"Search fixture"},
                    "sharing":"private","playback_count":187}],"next_href":"https://api-v2.soundcloud.com/users/42/tracks?cursor=next"}
                    """,
                "/users/42/tracks" => """
                    {"collection":[{"kind":"track","id":92,"title":"Studio track","user":{"id":42,"username":"Search fixture"},
                    "sharing":"private","playback_count":87}],"next_href":"https://api-v2.soundcloud.com/users/42/tracks?cursor=next"}
                    """,
                "/tracks/91" => Track,
                "/tracks/93" => """{"kind":"track","id":93,"title":"Older track"}""",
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
