using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Storage;
using Pookie.SoundCloud;
using System.Text.Json;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyScrollingUiAsync()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("POOKIE_PLAYBACK_QUEUE_ONLY") == "1")
            { await ShowWorkspaceAsync(); await VerifyPlaybackQueueAsync(); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_UI_POOL_ONLY") == "1")
            { await VerifyPooledPageViewsAsync(); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_GLOBAL_PLAYBACK_ONLY") == "1")
            { await VerifyGlobalPlaybackUiAsync(); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_SEARCH_QUEUE_ONLY") == "1")
            { await VerifySearchQueueUiAsync(); return; }
            if (Environment.GetEnvironmentVariable("POOKIE_FILTERED_QUEUE_ONLY") == "1")
            { await VerifyFilteredQueueUiAsync(); return; }
            Window.WindowSize = WindowSize.Resizable(1000, 840, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => Window.ClientSize.Width < 1001 && libraryColumns == 4);
            var fixtures = Enumerable.Range(1, 80).Select(id => new SoundCloudTrack
            {
                Id = 90000 + id, Title = "Scrolling fixture " + id, Duration = 120000,
                ArtworkUrl = $"https://i1.sndcdn.com/scroll-fixture-{id}.jpg",
                WaveformUrl = $"https://wave.sndcdn.com/scroll-fixture-{id}.json"
            }).ToArray();
            // Exercise real disk reads, image decoding and waveform parsing while
            // scrolling, without using the account or relying on network timing.
            await Task.Run(async () =>
            {
                var image = ArtworkFixtureBitmap(500);
                var waveform = System.Text.Encoding.UTF8.GetBytes("{\"height\":140,\"samples\":[20,70,140,35,90,55]}");
                var cache = new WaveformDiskCache(dataPaths);
                foreach (var track in fixtures)
                {
                    await imageDiskCache.WriteAsync(track.ArtworkUrl!, image, lifetime.Token);
                    await cache.WriteAsync(track.WaveformUrl!, waveform, lifetime.Token);
                }
            }, lifetime.Token);
            var previousSession = api.Session; var previousTransport = api.BrowserTransport;
            try
            {
                api.Session = new("fixture", "fixture-token", "Test");
                ShowLibraryTracks();
                if (Environment.GetEnvironmentVariable("POOKIE_DISPLAY_PROBE") == "1")
                {
                    var original = player;
                    player = new QueueVerificationPlayer();
                    try { await VerifyDisplayAsync(fixtures); } finally { player = original; }
                    return;
                }
                if (Environment.GetEnvironmentVariable("POOKIE_LIBRARY_SCROLL_PERF") == "1")
                { await ProbeLibraryScrollPerformanceAsync(fixtures.Take(32).ToArray()); return; }
                foreach (var listView in new[] { false, true })
                {
                    var transport = new PaginationBrowser(); api.BrowserTransport = transport;
                    libraryState.LikesMode.Value = listView ? TrackViewMode.Waveform : TrackViewMode.Cards;
                    ResetPageScrolling();
                    ReplaceTracks(new(fixtures.Take(30).ToArray(), "https://api-v2.soundcloud.com/users/42/likes?cursor=scroll"));
                    RestoreNavigationScroll(0);
                    await WaitForLikedLayoutAsync(() => NavigationScroll() is { ViewportHeight: > 100 } scroll &&
                        SmoothScroll.Maximum(scroll) > 1000 && smoothScrolls.ContainsKey(scroll));
                    var viewer = NavigationScroll()!;
                    if (OperatingSystem.IsWindows()) await VerifyPrecisionWheelAsync(viewer);
                    viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer)); CheckPageEnd();
                    await WaitForLikedLayoutAsync(() => transport.Calls == 1 && paginationLoading.Value);
                    viewer.SetScrollOffsets(0, SmoothScroll.Maximum(viewer) - 260);
                    var start = viewer.VerticalOffset; var target = start - 240;
                    var frames = 0;
                    void CountFrame() => frames++;
                    Window.FrameRendered += CountFrame;
                    try
                    {
                        smoothScrolls[viewer].Scroll(-240);
                        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset < start - 1 && viewer.VerticalOffset > target + 1);
                        var response = new { collection = fixtures.Skip(30).Select(track => new { track = new {
                            id = track.Id, title = track.Title, duration = track.Duration,
                            artwork_url = track.ArtworkUrl, waveform_url = track.WaveformUrl } }).ToArray(), next_href = (string?)null };
                        transport.Reply.SetResult(JsonSerializer.Serialize(response));
                        await WaitForLikedLayoutAsync(() => tracks.Count == 80 && !paginationLoading.Value);
                        await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - target) < 1);
                        if (frames < 3 || transport.Calls != 1)
                            throw new InvalidOperationException("Pagination interrupted scrolling or issued overlapping requests.");
                        if (listView)
                            await WaitForLikedLayoutAsync(() => likedRows.Values.Any(row => row.Track?.Id > 90020 && row.Waveform.HasSamples));
                        await WaitForLikedLayoutAsync(() => artworkLoader.LibraryCoverCache.Count >= 20);
                        Console.WriteLine($"LIKES_SCROLL_UI_OK: {(listView ? "list" : "grid")}, 50-track append during {frames} rendered frames; cached 500px covers/waveforms, preserved scroll destination");
                    }
                    finally { Window.FrameRendered -= CountFrame; }
                }
            }
            finally { api.Session = previousSession; api.BrowserTransport = previousTransport; }
            await VerifyScrolledPageNavigationAsync(fixtures);
        }
        catch (Exception error)
        { VerificationFailure = error; Environment.ExitCode = 1; Console.Error.WriteLine("SCROLLING_UI_FAILED: " + error); }
        finally { Window.Close(); }
    }

    private async Task VerifyScrolledPageNavigationAsync(SoundCloudTrack[] tracks)
    {
        ShowLibraryTracks();
        libraryState.LikesMode.Value = TrackViewMode.Waveform;
        ReplaceTracks(new(tracks, null));
        await WaitForLikedLayoutAsync(() => NavigationScroll() != null && SmoothScroll.Maximum(shellScroll) > 500);
        shellScroll.SetScrollOffsets(0, 320);
        await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady && PageContentScroll()!.VerticalOffset > 0);
        var savedOffset = shellScroll.VerticalOffset;
        var visibleRow = likedRows.Values.First(row => row.Track != null &&
            row.Cover.Bounds.Center.Y > ShellHeader.HeaderHeight && row.Cover.Bounds.Center.Y < shellScroll.Bounds.Bottom);
        var openedId = visibleRow.Track!.Id;
        var movedBeforeSwitch = false;
        void ObserveDeparture()
        {
            if (page.Value == Page.LibraryTracks && Math.Abs(shellScroll.VerticalOffset - savedOffset) > 1)
                movedBeforeSwitch = true;
        }
        shellScroll.ScrollChanged += ObserveDeparture;
        try { RouteWaveformClick(visibleRow.Cover.Bounds.Center); }
        finally { shellScroll.ScrollChanged -= ObserveDeparture; }
        if (movedBeforeSwitch)
            throw new InvalidOperationException("The likes page scrolled before the clicked track opened.");
        await WaitForLoginFrameAsync();
        if (page.Value != Page.Track || trackDetails.State?.Track.Id != openedId ||
            shellScroll.VerticalOffset > 1 || trackDetails.Scroll.VerticalOffset > 1)
            throw new InvalidOperationException("The clicked track did not open at the top.");
        await pageCoordinator.MoveAsync(-1);
        await WaitForLikedLayoutAsync(() => NavigationScroll() != null);
        if (Math.Abs(shellScroll.VerticalOffset - savedOffset) > 1)
            throw new InvalidOperationException("Back lost the likes scroll position");
        Console.WriteLine("SCROLLED_NAVIGATION_OK: track cover click and history scroll restoration");
    }

    private async Task VerifyPrecisionWheelAsync(ScrollViewer viewer)
    {
        smoothScrolls[viewer].Stop();
        viewer.SetScrollOffsets(0, Math.Min(500, SmoothScroll.Maximum(viewer) / 2));
        await WaitForLikedLayoutAsync(() => shellPageScroll.IsReady);
        using var motion = new SmoothScroll(viewer);
        var start = viewer.VerticalOffset;
        var step = ThemeManager.DefaultMetrics.ScrollWheelStep;
        motion.ScrollWheel(-1);
        if (Math.Abs(viewer.VerticalOffset - start) > .01)
            throw new InvalidOperationException("An ordinary wheel notch lost its animated transition.");
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset > start + 1 && viewer.VerticalOffset < start + step - 1);
        await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - start - step) < 1);
        motion.Stop();

        motion.ScrollWheel(-3);
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset > start + step + 1);
        var reversing = viewer.VerticalOffset;
        motion.ScrollWheel(1);
        await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - reversing) > .1);
        if (viewer.VerticalOffset >= reversing)
            throw new InvalidOperationException("A reversed wheel notch kept moving toward the previous accumulated scroll destination.");
        await WaitForLikedLayoutAsync(() => Math.Abs(viewer.VerticalOffset - (reversing - step)) < 1);
        motion.Stop();

        var precisionStart = viewer.VerticalOffset;
        motion.ScrollWheel(-.15);
        motion.ScrollWheel(-1); // A coalesced whole notch in the same precision stream.
        if (Math.Abs(viewer.VerticalOffset - precisionStart) > .01)
            throw new InvalidOperationException("Precision packets bypassed frame interpolation.");
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset > precisionStart + .1 && viewer.VerticalOffset < precisionStart + 1.15 * step);
        await WaitForLikedLayoutAsync(() => !motion.IsRunning);
        if (Math.Abs(viewer.VerticalOffset - precisionStart - 1.15 * step) > .1)
            throw new InvalidOperationException("Precision packet accumulation lost distance.");
        motion.ScrollWheel(-.3);
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset > precisionStart + 1.15 * step + .1);
        var precisionReversing = viewer.VerticalOffset;
        motion.ScrollWheel(.3);
        await WaitForLikedLayoutAsync(() => viewer.VerticalOffset < precisionReversing - .1);
        await WaitForLikedLayoutAsync(() => !motion.IsRunning);
        if (Math.Abs(viewer.VerticalOffset - precisionReversing + .3 * step) > .1)
            throw new InvalidOperationException("Touchpad reversal retained an old destination.");
        var disabledStart = viewer.VerticalOffset;
        motion.Enabled = false; motion.ScrollWheel(-.15);
        if (Math.Abs(viewer.VerticalOffset - disabledStart - .15 * step) > .1 || motion.IsRunning)
            throw new InvalidOperationException("Disabled smoothing still animated precision input.");
        motion.Enabled = true;
        motion.Scroll(500);
        typeof(SmoothScroll).GetField("timestamp",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
            .SetValue(motion,System.Diagnostics.Stopwatch.GetTimestamp()-System.Diagnostics.Stopwatch.Frequency*2);
        var resumed=viewer.VerticalOffset;
        motion.Scroll(ThemeManager.DefaultMetrics.ScrollWheelStep);
        await WaitForLikedLayoutAsync(()=>Math.Abs(viewer.VerticalOffset-resumed-step)<1);
        if(viewer.VerticalOffset>resumed+step+1)
            throw new InvalidOperationException("A resumed spring retained the old long scroll target.");
        motion.Stop();
        var registered=smoothScrolls[viewer];
        registered.Scroll(500);
        var inactive=viewer.VerticalOffset;
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
        typeof(Window).GetMethod("RaiseDeactivated",flags)!.Invoke(Window,[]);
        await WaitForLoginFrameAsync();
        typeof(Window).GetMethod("RaiseActivated",flags)!.Invoke(Window,[]);
        await WaitForLoginFrameAsync();
        if(Math.Abs(viewer.VerticalOffset-inactive)>1/Window.DpiScale)
            throw new InvalidOperationException("Window reactivation resumed an old scroll target.");
        registered.Scroll(step);
        await WaitForLikedLayoutAsync(()=>Math.Abs(viewer.VerticalOffset-inactive-step)<1);
        Console.WriteLine("PRECISION_WHEEL_OK: interpolated fractional/coalesced input, exact accumulated distance, prompt reversal, disabled preference, stale-frame and window-reactivation targets discarded");
    }
}
