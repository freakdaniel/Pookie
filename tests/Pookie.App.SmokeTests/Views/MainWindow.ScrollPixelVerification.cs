using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    // Compare the same native window with and without the layer optimizations.
    // GPU readback is opt-in and separate from performance measurements.
    private async Task CheckScrollPixelsAsync(string name)
    {
        MoveActionPointer(new(14, 110));
        await Task.Delay(950, _runtime.Lifetime.Token);
        await WaitForLoginFrameAsync();
        var element = ScrollPixelElements(name).First(e => e.FindVisualRoot() == Window && e.Bounds.Top > 130 &&
            e.Bounds.Bottom < Window.ClientSize.Height - 145 && e.Bounds.Width > 50);
        var bounds = element.Bounds;
        var wave = element is Grid grid
            ? _rowState.LikedRows.GetValueOrDefault(grid) ?? _collection.CollectionWaveRows.GetValueOrDefault(grid).Row : null;
        var artwork = wave?.TrackArt.Parent?.Parent as Border;
        var cache = artwork?.CacheMode;
        var clip = WindowPresentation.ClipOpacity(null);
        if (clip == null || (name.EndsWith("-art", StringComparison.Ordinal) && cache == null))
            throw new InvalidOperationException($"Missing optimized path for {name} comparison.");
        try
        {
            async Task<byte[]> PaintAsync(bool cached)
            {
                WindowPresentation.ClipOpacity(null) = cached ? clip : null;
                if (artwork != null) artwork.CacheMode = cached ? cache : null;
                element.InvalidateVisual();
                await WaitForLoginFrameAsync();
                await Task.Delay(100, _runtime.Lifetime.Token);
                await WaitForLoginFrameAsync();
                await WaitForLoginFrameAsync();
                if (element.Bounds != bounds || !Window.IsActive)
                    throw new InvalidOperationException($"Window moved during {name} comparison.");
                return ReadRowPixels(bounds);
            }

            if (name.EndsWith("-art", StringComparison.Ordinal))
                await CheckSettledButtonPixelsAsync(name, wave!);
            var direct = await PaintAsync(false);
            var retained = await PaintAsync(true);
            var reference = await PaintAsync(false);
            var (changed, max, unstable, total) = ComparePixels(direct, retained, reference, tolerance: 0);
            Console.WriteLine($"ROW_PIXELS {name} pixels={direct.Length / 4} changed={changed} max={max} mean={4d * total / (3 * direct.Length):F5} unstable={unstable}");
            if (direct.Distinct().Count() < 12)
                throw new InvalidOperationException($"Empty {name} capture.");
            if (max > 2 || unstable > 0)
                throw new InvalidOperationException($"Native {name} row changed, max={max}, unstable={unstable}.");
        }
        finally
        {
            WindowPresentation.ClipOpacity(null) = clip;
            if (artwork != null) artwork.CacheMode = cache;
        }
    }

    // Capture after the artwork has entered the window cache. Capturing it
    // immediately on a rebind can take the live path and hide a blank sample.
    private async Task CheckSettledButtonPixelsAsync(string name, LikedTrackRow row)
    {
        if (row.TrackArt.Source is not ImageSource original)
            throw new InvalidOperationException($"Missing artwork for {name}.");
        var suspended = _collectionView.LibraryHoverSuspended;
        var glass = row.TrackArtGlass;
        var play = row.PlayButton.Bounds;
        var like = FindLikeAction(row.Root).Bounds;
        // Flat artwork should have exactly the same tone under the glass.
        // Sample away from the icon, rim and connected corners.
        byte[] Read(Rect bounds) => ReadRowPixels(new Rect(bounds.X + 5, bounds.Center.Y - 1, 3, 3));
        try
        {
            _collectionView.LibraryHoverSuspended = true;
            row.SetTrackArt(ImageSource.FromBgraPixels(1, 1, [255, 255, 255, 255], hasAlpha: false));
            await Task.Delay(150, _runtime.Lifetime.Token);
            if (glass.HasBlurredArtwork || !Window.IsActive)
                throw new InvalidOperationException($"Missing scrolling state for {name}.");
            var beforePlay = Read(play);
            var beforeLike = Read(like);
            _collectionView.LibraryHoverSuspended = false;
            await WaitForLikedLayoutAsync(() => { glass.Prepare(); return glass.IsCurrent; });
            await Task.Delay(150, _runtime.Lifetime.Token);
            var playDiff = ComparePixels(beforePlay, Read(play), beforePlay, 0).Max;
            var likeDiff = ComparePixels(beforeLike, Read(like), beforeLike, 0).Max;
            var brightness = glass.Brightness(play);
            Console.WriteLine($"ROW_GLASS_PIXELS {name} play={playDiff} like={likeDiff} brightness={brightness:F1}");
            if (!Window.IsActive || brightness < 90 || playDiff > 2 || likeDiff > 2)
                throw new InvalidOperationException($"Artwork buttons changed when scrolling stopped in {name}.");
        }
        finally
        {
            _collectionView.LibraryHoverSuspended = suspended;
            row.SetTrackArt(original);
        }
        await WaitForLikedLayoutAsync(() => { glass.Prepare(); return glass.IsCurrent; });
        await Task.Delay(150, _runtime.Lifetime.Token);
    }

    private IEnumerable<FrameworkElement> ScrollPixelElements(string name) => name switch
    {
        "library-Cards" => _likes.LikedTiles.Values.Select(tile => tile.Root),
        "library-List" or "playlist-List" => _rowState.CompactTrackRows.Where(row => row.Track != null &&
            row.CollectionRow == name.StartsWith("playlist", StringComparison.Ordinal)).Select(row => row.Root),
        "playlist-Waveform-art" => _collection.CollectionWaveRows.Keys,
        _ => _rowState.LikedRows.Keys
    };

    // Exercise both viewport edges, fractional scrolling, recycled rows and a
    // direction change. Compare against a rebuild at the *same* scroll offset.
    private async Task CheckMovingRowsAsync(string name)
    {
        var viewer = _shellControls.ShellScroll;
        var start = viewer.VerticalOffset;
        var crop = new Rect(50, 154, Window.ClientSize.Width - 100, Window.ClientSize.Height - 299);
        var covered = WindowPresentation.ClipCovered(null) ?? throw new InvalidOperationException("Missing clip hook.");
        byte[]? moved = null, full = null, restored = null;
        var steps = 0;
        var pixels = 0L;
        var changed = 0;
        var max = 0;
        var unstable = 0;

        async Task RebuildAsync(bool optimized)
        {
            WindowPresentation.ClipCovered(null) = optimized ? covered : null;
            foreach (var row in ScrollPixelElements(name))
                if (row.FindVisualRoot() == Window) row.InvalidateVisual();
            viewer.InvalidateVisual();
            await WaitForLoginFrameAsync();
            await WaitForLoginFrameAsync();
        }

        try
        {
            await RebuildAsync(true);
            foreach (var offset in new[] { 1.0, 7.3, 37, 71.2, 142, 288.8, 320.25, 663, 550.1, 200, 1, 0 })
            {
                var previous = viewer.VerticalOffset;
                viewer.SetScrollOffsets(0, start + offset);
                await WaitForLoginFrameAsync();
                await WaitForLoginFrameAsync();
                var position = viewer.VerticalOffset;
                if (previous == position || !Window.IsActive)
                    throw new InvalidOperationException($"Missing {name} scroll at {offset}.");
                moved = ReadRowPixels(crop, moved);
                await RebuildAsync(false);
                full = ReadRowPixels(crop, full);
                await RebuildAsync(true);
                restored = ReadRowPixels(crop, restored);
                if (viewer.VerticalOffset != position || !Window.IsActive)
                    throw new InvalidOperationException($"Unstable {name} viewport at {offset}.");
                if (steps == 0 && full.Distinct().Take(12).Count() < 12)
                    throw new InvalidOperationException($"Empty {name} viewport.");
                var result = ComparePixels(full, moved, restored);
                changed += result.Changed;
                max = Math.Max(max, result.Max);
                unstable += result.Unstable;
                if (max > 2 || unstable != 0)
                    throw new InvalidOperationException($"Native {name} scroll changed at {offset}, max={max}, unstable={unstable}.");
                steps++;
                pixels += full.Length / 4;
            }
            Console.WriteLine($"ROW_MOTION_PIXELS {name} steps={steps} pixels={pixels} changed={changed} max={max} unstable={unstable}");
        }
        finally
        {
            WindowPresentation.ClipCovered(null) = covered;
            viewer.SetScrollOffsets(0, start);
        }
    }

    private static (int Changed, int Max, int Unstable, long Total) ComparePixels(
        byte[] before, byte[] after, byte[] restored, int tolerance = 2)
    {
        if (before.Length != after.Length || before.Length != restored.Length || before.Length == 0)
            throw new InvalidOperationException("Native pixel capture dimensions changed.");
        var changed = 0;
        var max = 0;
        var unstable = 0;
        var total = 0L;
        for (int i = 0; i < before.Length; i += 4)
        {
            var worst = 0;
            for (int channel = i; channel < i + 3; channel++)
            {
                if (Math.Abs(before[channel] - restored[channel]) > tolerance) unstable++;
                var error = Math.Abs(before[channel] - after[channel]);
                total += error;
                worst = Math.Max(worst, error);
            }
            if (worst != 0) changed++;
            max = Math.Max(max, worst);
        }
        return (changed, max, unstable, total);
    }

    private byte[] ReadRowPixels(Rect bounds, byte[]? pixels = null)
    {
        var scale = Window.DpiScale;
        var width = (int)Math.Round(bounds.Width * scale);
        var height = (int)Math.Round(bounds.Height * scale);
        if (ProbeDwmFlush() < 0) throw new InvalidOperationException("Window synchronization failed.");
        var window = ProbeGetDC(Window.Handle);
        var scratch = CreateCompatibleDC(window);
        // BITMAPINFOHEADER with a top-down 32-bit RGB surface.
        var bitmap = CreateDIBSection(window, [40, width, -height, 32 << 16 | 1, 0, 0, 0, 0, 0, 0], 0, out var bits, 0, 0);
        var previous = SelectObject(scratch, bitmap);
        try
        {
            if (window == 0 || scratch == 0 || bits == 0 || previous == 0 ||
                !BitBlt(scratch, 0, 0, width, height, window, (int)Math.Round(bounds.X * scale),
                    (int)Math.Round(bounds.Y * scale), 0x00CC0020) || !GdiFlush())
                throw new InvalidOperationException("Could not read the row from the application window.");
            pixels ??= new byte[checked(width * height * 4)];
            if (pixels.Length != width * height * 4) throw new InvalidOperationException("Capture size changed.");
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            SelectObject(scratch, previous);
            DeleteObject(bitmap);
            DeleteDC(scratch);
            ProbeReleaseDC(Window.Handle, window);
        }
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, int[] info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dc, int x, int y, int width, int height, nint source, int sx, int sy, int raster);
}
