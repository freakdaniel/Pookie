using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Observe the actual X11 window. Rendering a second copy offscreen would
    // miss pixels left behind in the retained frame outside the results.
    private async Task VerifySearchRenderingAsync(int passes)
    {
        Window.WindowSize = WindowSize.Resizable(1536, 795, minWidth: 1000, minHeight: 680);
        _playerControls.PlayerVisible.Value = true;
        await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - 1536) < 1);
        var display = XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("The search rendering probe needs an X11 display.");
        var background = PopupAppearance.AppBackground;
        var expected = (nuint)(background.R << 16 | background.G << 8 | background.B);
        Point[] outside = [new(650, 114), new(1050, 114), new(24, 360), new(1512, 360)];
        var frames = 0;
        string? failure = null;
        void Observe()
        {
            frames++;
            foreach (var point in outside)
            {
                var pixel = ReadNativeChatVideoPixel(display, point);
                if (pixel != expected)
                    failure ??= $"Unexpected RGB {pixel:x6} at {point} in search frame {frames}.";
            }
        }

        try
        {
            WindowPresentation.FramePresented(Window) += Observe;
            for (var pass = 0; pass < passes; pass++)
            {
                var tracks = Enumerable.Range(1, 12).Select(i => new SoundCloudTrack
                {
                    Id = 90000 + pass * 12 + i, Title = $"Song {i}", Duration = 123000,
                    User = new() { Id = 42, Username = "Test" }
                }).ToArray();
                var art = ImageSource.FromBytes(ArtworkFixtureBitmap(184));
                foreach (var track in tracks) _artwork.Loader.LibraryCoverCache[track.Id] = art;
                _playbackState.CurrentTrack = tracks[0];
                var items = tracks.Select(LibraryItem.FromTrack).Append(LibraryItemRules.ForUser(new() { Id = 77, Username = "Test" })).ToArray();
                await _navigation.PageCoordinator.LoadAsync(new(Page.Search, Search: $"test{pass}", Section: SearchSection.All), async _ =>
                {
                    _searchState.Section.Value = SearchSection.All;
                    _search.SearchHeading.Value = $"Search results for test{pass}";
                    _search.SearchLoading.Value = true;
                    _search.SetSearchResults(new([], null));
                    await Task.Delay(85 + pass % 7 * 8, _runtime.Lifetime.Token);
                    _search.SetSearchResults(new(items, null));
                });
                await WaitForLikedLayoutAsync(() => !_searchState.SearchLoadingView.Skeleton.IsVisible);
                await WaitForLoginFrameAsync();
                if (failure != null) throw new InvalidOperationException(failure);
                if ((pass + 1) % 20 == 0)
                    Console.WriteLine($"SEARCH_RENDER passes={pass + 1} frames={frames} managedMB={GC.GetTotalMemory(false) / 1048576}");
            }
            if (frames < passes * 2) throw new InvalidOperationException("Too few presented frames to verify search loading.");
            Console.WriteLine($"SEARCH_RENDER_OK passes={passes} frames={frames} scale={Window.DpiScale}");
        }
        finally
        {
            WindowPresentation.FramePresented(Window) -= Observe;
            XCloseDisplay(display);
        }
    }
}
