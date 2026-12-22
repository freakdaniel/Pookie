using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Run this flag in an isolated compositor at the desired refresh rate. Frame
    // timing is diagnostic; functional bounds above do not depend on GPU speed.
    private async Task ProbePooledPagePerformanceAsync(SoundCloudUser user, SoundCloudTrack[] tracks, LibraryItem[] publications)
    {
        var trackItems = tracks.Take(1000).Select(LibraryItem.FromTrack).ToArray();
        var raster = typeof(TrackWaveform).GetField("raster", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var gaps = new List<double>(); var layouts = new List<double>(); var renders = new List<double>();
        long previousFrame = 0;
        void Sample()
        {
            var now = Stopwatch.GetTimestamp();
            if (previousFrame != 0) gaps.Add(Stopwatch.GetElapsedTime(previousFrame, now).TotalMilliseconds);
            previousFrame = now;
            var frame = Window.LastFramePerformanceStats;
            layouts.Add(frame.LayoutMs); renders.Add(frame.RenderBodyMs);
        }
        for (var cycle = -3; cycle < 20; cycle++)
        {
            var allocated = GC.GetTotalAllocatedBytes(false);
            foreach (var name in new[] { "search", "profile-tracks", "profile-publications", "track-related" })
            {
                gaps.Clear(); layouts.Clear(); renders.Clear(); previousFrame = 0;
                Window.FrameRendered += Sample;
                try
                {
                    if (name == "search")
                    {
                        _navigation.PageCoordinator.Begin(new(Page.Search, Search: "pool", Section: SearchSection.Tracks));
                        _searchState.Section.Value = SearchSection.Tracks; _search.SetSearchResults(new(trackItems, null));
                    }
                    else if (name.StartsWith("profile", StringComparison.Ordinal))
                    {
                        var section = name == "profile-tracks" ? UserSection.Tracks : UserSection.Overview;
                        _navigation.PageCoordinator.Begin(new(Page.UserProfile, Item: LibraryItemRules.ForUser(user), UserSection: section));
                        _profiles.SelectedSection.Value = section;
                        _profiles.ProfileState = new(user, new() { [section] = new(section == UserSection.Tracks ? trackItems : publications, null) }, [], [], [], false);
                        _profiles.RenderUserProfile();
                    }
                    else
                    {
                        _navigation.PageCoordinator.Begin(new(Page.Track, Item: trackItems[0]));
                        _track.Details.State = new(tracks[0], new([], null), new([], null), false, false)
                        { MetadataLoading = false, SidebarLoading = false, Sections = new Dictionary<TrackSection, LibraryPage>
                            { [TrackSection.Related] = new(trackItems, null) } };
                        _track.Details.Section.Value = TrackSection.Related; _track.Details.RenderTrackSection();
                    }
                    _shellControls.ShellScroll.SetScrollOffsets(0, 0);
                    await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 20000);
                    var maximum = Math.Min(2400, SmoothScroll.Maximum(_shellControls.ShellScroll));
                    for (var step = 0; step < 12; step++)
                    {
                        _shellControls.ShellScroll.SetScrollOffsets(0, maximum * (step < 6 ? step : 11 - step) / 5);
                        await WaitForLoginFrameAsync();
                    }
                }
                finally { Window.FrameRendered -= Sample; }
                Console.WriteLine("UI_POOL_PERF_PAGE " + JsonSerializer.Serialize(new
                {
                    phase = cycle < 0 ? "warmup" : "measured", cycle, page = name, frames = renders.Count,
                    gap95Ms = Percentile(gaps, .95), gapMaxMs = Percentile(gaps, 1),
                    layout95Ms = Percentile(layouts, .95), render95Ms = Percentile(renders, .95)
                }));
            }
            var rows = _rowState.LikedRows.Values.Concat(_profiles.UserPublicationRows).Concat(_track.Details.SectionRows)
                .Concat(_search.SearchViews.Values.Select(view => view.LibraryTrack).OfType<LikedTrackRow>()).Distinct().ToArray();
            var buffers = rows.Select(row => raster.GetValue(row.Waveform)).OfType<WriteableBitmap>().Distinct().ToArray();
            if (_profiles.UserPublicationViews.Count > 30 || _track.Details.SectionRowPool.Count > 20 || _search.SearchViews.Count > 100 || rows.Length > 128)
                throw new InvalidOperationException("Repeated pooled-page navigation exceeded its bounded control budget.");
            using var process = Process.GetCurrentProcess();
            Console.WriteLine("UI_POOL_PERF_CYCLE " + JsonSerializer.Serialize(new
            {
                phase = cycle < 0 ? "warmup" : "measured", cycle,
                allocatedBytes = GC.GetTotalAllocatedBytes(false) - allocated,
                managedBytes = GC.GetTotalMemory(false), workingSetBytes = process.WorkingSet64,
                rows = rows.Length, buffers = buffers.Length,
                rasterBytes = buffers.Sum(bitmap => (long)bitmap.PixelWidth * bitmap.PixelHeight * 4),
                searchSlots = _search.SearchViews.Count, publicationSlots = _profiles.UserPublicationViews.Count, relatedSlots = _track.Details.SectionRowPool.Count
            }));
        }
        Console.WriteLine("UI_POOL_PERF_OK: 3 warmup and 20 measured navigation/rebind/scroll cycles; timing diagnostics and bounded resource snapshots");

        static double Percentile(List<double> samples, double quantile)
        {
            if (samples.Count == 0) return 0;
            samples.Sort(); return samples[Math.Min(samples.Count - 1, (int)(samples.Count * quantile))];
        }
    }
}
