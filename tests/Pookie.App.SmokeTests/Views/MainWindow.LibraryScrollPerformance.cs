using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task ProbeLibraryScrollPerformanceAsync(SoundCloudTrack[] fixtures)
    {
        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive);
        // Eliminate network/decode timing while exercising real GPU uploads,
        // virtualization, waveform appearance/hover and artwork glass.
        foreach (var track in fixtures)
        {
            _artwork.Loader.LibraryCoverCache[track.Id] = await Task.Run(() => ArtworkLoader.PrepareImage(ArtworkFixtureBitmap(500), 500), _runtime.Lifetime.Token);
            _rows.WaveformRequests[track.WaveformUrl!] = Task.FromResult<float[]?>(Enumerable.Range(0, 1000)
                .Select(i => (float)(.2 + .7 * Math.Abs(Math.Sin(i * .077)))).ToArray());
        }
        const string artUrl = "https://i1.sndcdn.com/scroll-art-original.jpg";
        _artwork.Loader.TrackArtRequests[artUrl] = Task.FromResult<ImageSource?>(TrackArtFixture());
        var withArt = fixtures.Select(t => t with { Visuals = new(true, [new(artUrl)]) }).ToArray();
        foreach (var mode in new[] { TrackViewMode.Cards, TrackViewMode.List, TrackViewMode.Waveform })
        {
            _libraryView.State.LikesMode.Value = mode;
            _likes.ReplaceTracks(new(fixtures, null));
            await MeasureScrollCaseAsync("library-" + mode);
        }
        _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        _likes.ReplaceTracks(new(withArt, null));
        await MeasureScrollCaseAsync("library-Waveform-art");
        var transport = new CollectionFixtureTransport();
        _runtime.Api.BrowserTransport = transport; _identity.User = new() { Id = 42, Username = "Scroll fixture" }; _identity.SignedIn.Value = true;
        await _library.OpenLibraryItemAsync(LibraryData.FromPlaylist(transport.Playlist));
        _libraryView.State.Collection = new(withArt.Select(LibraryItem.FromTrack).ToArray(), null);
        _libraryView.State.CollectionMode.Value = TrackViewMode.List; _collection.RefreshCollectionTracks();
        await MeasureScrollCaseAsync("playlist-List");
        _libraryView.State.CollectionMode.Value = TrackViewMode.Waveform; _collection.RefreshCollectionTracks();
        await MeasureScrollCaseAsync("playlist-Waveform-art");
        Console.WriteLine("LIBRARY_SCROLL_PERF_OK: cached covers/waves, cold/warm row traversal and wheel bursts");
    }

    private async Task MeasureScrollCaseAsync(string name)
    {
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000);
        var viewer = _shellControls.ShellScroll;
        var motion = _navigation.SmoothScrolls[viewer];
        motion.Stop();
        var start = 220d;
        var span = Math.Min(1600, SmoothScroll.Maximum(viewer) - start - 1);
        viewer.SetScrollOffsets(0, start);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady);
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("POOKIE_SCROLL_CACHE_PIXELS") == "1")
        {
            await CheckScrollPixelsAsync(name);
            await CheckMovingRowsAsync(name);
            return;
        }
        MoveActionPointer(new(Window.ClientSize.Width * .55, _shellControls.ShellScroll.Bounds.Center.Y));
        for (var pass = 0; pass < 2; pass++)
        {
            var times = new List<double>(); var draws = new List<double>(); var layouts = new List<double>();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 160; i++)
            {
                var offset = start + span * (i < 80 ? i : 159 - i) / 79;
                var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Presented() => frame.TrySetResult();
                Window.FrameRendered += Presented;
                var watch = Stopwatch.StartNew();
                try
                {
                    viewer.SetScrollOffsets(0, offset); Window.InvalidateVisual();
                    await frame.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
                }
                finally { Window.FrameRendered -= Presented; }
                var stats = Window.LastFramePerformanceStats;
                times.Add(watch.Elapsed.TotalMilliseconds); draws.Add(stats.RenderBodyMs); layouts.Add(stats.LayoutMs);
            }
            times.Sort(); draws.Sort(); layouts.Sort();
            Console.WriteLine($"SCROLL_PERF {name} pass={pass} p50={times[80]:F2} p95={times[152]:F2} max={times[^1]:F2} over20={times.Count(t => t > 20)} draw95={draws[152]:F2} layout95={layouts[152]:F2} allocMB={(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1048576d:F2} rows={_rowState.LikedRows.Count}");
        }
        var gaps = new List<double>(512); var renders = new List<double>(512); long previous = 0;
        var presented = new List<(long Timestamp, long Frame, double Offset)>(512);
        void AfterPresent() => presented.Add((Stopwatch.GetTimestamp(), Window.LastFramePerformanceStats.FrameIndex, viewer.VerticalOffset));
        void Sample()
        {
            var now = Stopwatch.GetTimestamp();
            if (previous != 0) gaps.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now; renders.Add(Window.LastFramePerformanceStats.FrameMs);
        }
        Window.FrameRendered += Sample;
        WindowPresentation.FramePresented(Window) += AfterPresent;
        try
        {
            for (var i = 0; i < 16; i++)
            { motion.ScrollWheel(i < 8 ? -2 : 2); await Task.Delay(90, _runtime.Lifetime.Token); }
            await Task.Delay(300, _runtime.Lifetime.Token);
        }
        finally
        {
            WindowPresentation.FramePresented(Window) -= AfterPresent;
            Window.FrameRendered -= Sample;
            motion.Stop();
        }
        if (gaps.Count < 2) throw new InvalidOperationException($"Insufficient wheel frames for {name}.");
        var changes = gaps.Zip(gaps.Skip(1), (a, b) => Math.Abs(b - a)).Order().ToArray();
        Console.WriteLine($"WHEEL_JITTER {name} intervals={gaps.Count} over11={gaps.Count(t => t > 11)} range={gaps.Max() - gaps.Min():F2} " +
            $"delta95={changes[(int)(changes.Length * .95)]:F2} deltaMax={changes[^1]:F2} jumpsOver2={changes.Count(d => d > 2)}");
        gaps.Sort(); renders.Sort();
        Console.WriteLine($"WHEEL_PERF {name} frames={renders.Count} gap95={gaps[(int)(gaps.Count * .95)]:F2} gap99={gaps[(int)(gaps.Count * .99)]:F2} gapMax={gaps[^1]:F2} over33={gaps.Count(gap => gap > 33.4)} render95={renders[(int)(renders.Count * .95)]:F2} renderMax={renders[^1]:F2}");
        // The last hover redraw can arrive long after motion stops. Keep the
        // full series above, and measure visible movement separately, after
        // native presentation. Repeated positions during motion accrue time
        // until the next changed offset, so a dropped update stays visible.
        var intervals = new List<double>(presented.Count);
        var last = 0;
        for (var i = 1; i < presented.Count; ++i)
        {
            if (presented[i].Offset == presented[last].Offset) continue;
            intervals.Add(Stopwatch.GetElapsedTime(presented[last].Timestamp, presented[i].Timestamp).TotalMilliseconds);
            last = i;
        }
        if (intervals.Count < 2) throw new InvalidOperationException($"Insufficient presented motion for {name}.");
        var deltas = intervals.Zip(intervals.Skip(1), (a, b) => Math.Abs(b - a)).Order().ToArray();
        intervals.Sort();
        Console.WriteLine($"WHEEL_MOTION {name} frames={intervals.Count + 1} frame_range={presented[0].Frame}-{presented[last].Frame} " +
            $"p50={intervals[intervals.Count / 2]:F2} p95={intervals[(int)(intervals.Count * .95)]:F2} max={intervals[^1]:F2} " +
            $"over11={intervals.Count(t => t > 11)} range={intervals[^1] - intervals[0]:F2} delta95={deltas[(int)(deltas.Length * .95)]:F2} " +
            $"deltaMax={deltas[^1]:F2} jumpsOver2={deltas.Count(d => d > 2)}");
        if (Environment.GetEnvironmentVariable("POOKIE_PERF_CAPTURE") is { Length: > 0 } path)
            File.WriteAllText(Path.ChangeExtension(path, name + ".motion.json"), System.Text.Json.JsonSerializer.Serialize(
                presented.Select(p => new { p.Frame, p.Offset, TimestampMs = Stopwatch.GetElapsedTime(presented[0].Timestamp, p.Timestamp).TotalMilliseconds })));
        if (name.Contains("Waveform")) await VerifyScrollRasterReuseAsync(viewer, start, span);
    }

    private async Task VerifyScrollRasterReuseAsync(ScrollViewer viewer, double start, double span)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var field = typeof(TrackWaveform).GetField("raster", flags)!;
        var buffers = new Dictionary<TrackWaveform, WriteableBitmap>();
        var tracksSeen = new HashSet<long>();
        var rowsBefore = _rowState.LikedRows.Count;
        for (var i = 0; i < 80; i++)
        {
            viewer.SetScrollOffsets(0, start + span * (i < 40 ? i : 79 - i) / 39);
            await WaitForLoginFrameAsync();
            foreach (var row in _rowState.LikedRows.Values.Where(r => r.Track != null && r.Root.FindVisualRoot() == Window))
            {
                tracksSeen.Add(row.Track!.Id);
                if (field.GetValue(row.Waveform) is not WriteableBitmap bitmap) continue;
                if (buffers.TryGetValue(row.Waveform, out var previous) && previous.PixelWidth == bitmap.PixelWidth &&
                    previous.PixelHeight == bitmap.PixelHeight && !ReferenceEquals(previous, bitmap))
                    throw new InvalidOperationException("Scrolling rebuilt a same-size pooled waveform bitmap.");
                buffers[row.Waveform] = bitmap;
            }
        }
        if (buffers.Count < 2 || tracksSeen.Count < 8 || _rowState.LikedRows.Count > rowsBefore + 1)
            throw new InvalidOperationException($"Scroll reuse did not traverse tracks in a bounded pool: buffers={buffers.Count}, tracks={tracksSeen.Count}, rows={rowsBefore}->{_rowState.LikedRows.Count}.");
        Console.WriteLine($"SCROLL_RASTER_REUSE_OK: {tracksSeen.Count} tracks, {buffers.Count} reusable buffers, bounded row pool");
    }
}
