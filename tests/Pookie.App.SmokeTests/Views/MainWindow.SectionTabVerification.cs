using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifySectionTabsAsync()
    {
        Button Tab(string title) => (Button)VisualTree.Find(Window.Content, element => element is Button button &&
            (button.StyleName == "section-button" || button is HeaderButton && _shell.TopNavigation.IsAncestorOf(button)) &&
            button.FindVisualChild<TextBlock>() is TextBlock label && label.Text == title)!;
        async Task StableActive(Button button, string name)
        {
            await WaitForLikedLayoutAsync(() => button.ActualWidth > 20 && _shellControls.ShellPageScroll.IsReady &&
                _pages.PageScroll.PendingOffset == null && !_navigation.NavigationHistory[_pages.NavigationIndex].Pending);
            RouteWaveformPointer(new Point(2, 2));
            await WaitForLoginFrameAsync();
            bool Settled()
            {
                var settled = button.FindVisualChild<TextBlock>() is TextBlock { Foreground: var color } && color == Color.White;
                VisualTree.Visit(button, element =>
                {
                    if (element is Image or TextBlock or Border && element is UIElement visual && visual.Opacity is > 0 and < 1)
                        settled = false;
                });
                return settled;
            }
            await WaitForLikedLayoutAsync(Settled);
            if (button.IsEnabled || button.Focus() || button.FindVisualChild<TextBlock>() is not TextBlock { Foreground: var foreground } || foreground != Color.White)
                throw new InvalidOperationException($"Active {name} is clickable, focusable or lost its white label");
            var before = CaptureSectionButton(button);
            var generation = _navigation.NavigationGeneration; var historyCount = _navigation.NavigationHistory.Count;
            var offset = _shellControls.ShellScroll.VerticalOffset;
            var center = new Point(button.Bounds.X + button.ActualWidth / 2, button.Bounds.Y + button.ActualHeight / 2);
            async Task ObserveUnchanged(string input)
            {
                // Nav icons/labels transition over 250 ms. Inspect every
                // rendered frame throughout that interval, including geometry.
                var started = Stopwatch.GetTimestamp();
                do
                {
                    await WaitForLoginFrameAsync();
                    if (!before.SequenceEqual(CaptureSectionButton(button)) || generation != _navigation.NavigationGeneration ||
                        historyCount != _navigation.NavigationHistory.Count || offset != _shellControls.ShellScroll.VerticalOffset)
                        throw new InvalidOperationException($"{input} changed active {name}: generation={generation}/{_navigation.NavigationGeneration}, history={historyCount}/{_navigation.NavigationHistory.Count}, offset={offset}/{_shellControls.ShellScroll.VerticalOffset}.");
                }
                while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 250);
            }
            RouteWaveformPointer(center);
            await ObserveUnchanged("Hover");
            for (var click = 0; click < 3; click++) RouteWaveformClick(center);
            await ObserveUnchanged("Repeated clicks");
        }

        await _navigation.PageCoordinator.OpenAsync(Page.Home);
        await StableActive(Tab("Главная"), "top-bar home");
        await _navigation.PageCoordinator.OpenAsync(Page.Feed);
        await StableActive(Tab("Лента"), "top-bar feed");
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        var overview = Tab("Обзор");
        var overviewLabel = (TextBlock)overview.FindVisualChild<TextBlock>()!;
        var overviewLine = (Border)VisualTree.Find(overview, element => element is Border { Height: 2 })!;
        void CheckOverviewEntry()
        {
            if (overviewLabel.Foreground != Color.White || overviewLine.Opacity != 1)
                throw new InvalidOperationException($"Library opened with a fading Overview tab: label={overviewLabel.Foreground}, line={overviewLine.Opacity}.");
        }
        CheckOverviewEntry();
        await WaitForLoginFrameAsync();
        CheckOverviewEntry();
        await StableActive(Tab("Библиотека"), "top-bar library overview");
        await StableActive(overview, "library overview tab");
        RouteWaveformPointer(new Point(2, 2)); // Hover would keep the outgoing label white.
        _likes.ShowLibraryTracks(); _likes.LikedFilter.Text = ""; _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        await WaitForLikedLayoutAsync(() => overviewLine.Opacity is > 0 and < 1 &&
            overviewLabel.Foreground.A > ShellAppearance.Muted.A && overviewLabel.Foreground.A < 255);
        _likes.ReplaceTracks(new(Enumerable.Range(90000, 30).Select(id => new SoundCloudTrack { Id = id, Title = "Трек " + id }).ToArray(), null));
        await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() is { } scroll && SmoothScroll.Maximum(scroll) > 300);
        _pages.NavigationScroll()!.SetScrollOffsets(0, 20);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && Math.Abs(_pages.NavigationScroll()!.VerticalOffset - 20) < 1);
        await StableActive(Tab("Лайки"), "scrolled likes tab");
        var library = Tab("Библиотека");
        if (!library.IsEnabled) throw new InvalidOperationException("Top-bar library overview is unavailable from a child page");
        RouteWaveformClick(new Point(library.Bounds.X + library.ActualWidth / 2, library.Bounds.Y + library.ActualHeight / 2));
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.Library && !library.IsEnabled);
        await StableActive(library, "library overview after child-page navigation");
        await _navigation.PageCoordinator.OpenAsync(Page.Home);
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        CheckOverviewEntry();

        await _navigation.PageCoordinator.LoadAsync(new(Page.Search, Search: "fixture", Section: SearchSection.Tracks), _ =>
        {
            _searchState.Query.Value = "fixture"; _searchState.Section.Value = SearchSection.Tracks;
            _search.SearchHeading.Value = "Результаты для «fixture»";
            _search.SetSearchResults(new(_likesState.Tracks.Select(LibraryItem.FromTrack).ToArray(), null));
            return Task.CompletedTask;
        });
        await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() is { } scroll && SmoothScroll.Maximum(scroll) > 300);
        _pages.NavigationScroll()!.SetScrollOffsets(0, 20);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && Math.Abs(_pages.NavigationScroll()!.VerticalOffset - 20) < 1);
        await StableActive(Tab("Треки"), "scrolled search tracks tab");
        CaptureUiPreview("active-search-tab");
        var all = Tab("Всё");
        var label = (TextBlock)all.FindVisualChild<TextBlock>()!;
        RouteWaveformPointer(new Point(all.Bounds.X + all.ActualWidth / 2, all.Bounds.Y + all.ActualHeight / 2));
        await WaitForLikedLayoutAsync(() => label.Foreground == Color.White);
        if (!all.IsEnabled || all.Background != Color.Transparent)
            throw new InvalidOperationException("Inactive search tab lost its interaction or acquired a hover background");
        RouteWaveformPointer(new Point(2, 2));
        await WaitForLikedLayoutAsync(() => label.Foreground == ShellAppearance.Muted);
        Console.WriteLine("UI_SECTION_TABS_OK: active tabs remain white without hover/click changes, reject mouse and keyboard activation, preserve scroll and navigation generation, and allow library overview from child pages; inactive hover remains available");
    }

    private async Task VerifyTabHoverFadeAsync(Button tab)
    {
        var label = (TextBlock)tab.FindVisualChild<TextBlock>()!;
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => label.Foreground == ShellAppearance.Muted);
        var intermediate = false;
        void Sample() => intermediate |= label.Foreground.A > ShellAppearance.Muted.A && label.Foreground.A < 255;
        Window.FrameRendered += Sample;
        try
        {
            MoveActionPointer(SettingsCenter(tab));
            await WaitForLikedLayoutAsync(() => label.Foreground == Color.White);
            if (!intermediate || tab.Background.A != 0)
                throw new InvalidOperationException("The inactive tab must brighten gradually on a transparent background.");
        }
        finally { Window.FrameRendered -= Sample; MoveActionPointer(new(2, 2)); }
    }

    private byte[] CaptureSectionButton(FrameworkElement button, FrameworkElement? renderRoot = null)
    {
        var scale = Window.DpiScale;
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
            (int)Math.Ceiling(button.ActualWidth * scale), (int)Math.Ceiling(button.ActualHeight * scale), scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface);
        context.Clear(Color.Transparent);
        context.Translate(-button.Bounds.X, -button.Bounds.Y);
        (renderRoot ?? button).Render(context);
        context.EndFrame();
        return ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan().ToArray();
    }
}
