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
        await Task.Delay(950, lifetime.Token);
        await WaitForLoginFrameAsync();
        IEnumerable<FrameworkElement> candidates = name switch
        {
            "library-Cards" => likedTiles.Values.Select(tile => tile.Root),
            "library-List" or "playlist-List" => compactTrackRows.Where(row => row.Track != null &&
                row.CollectionRow == name.StartsWith("playlist", StringComparison.Ordinal)).Select(row => row.Root),
            "playlist-Waveform-art" => collectionWaveRows.Keys,
            _ => likedRows.Keys
        };
        var element = candidates.First(e => e.FindVisualRoot() == Window && e.Bounds.Top > 130 &&
            e.Bounds.Bottom < Window.ClientSize.Height - 145 && e.Bounds.Width > 50);
        var bounds = element.Bounds;
        var wave = element is Grid grid
            ? likedRows.GetValueOrDefault(grid) ?? collectionWaveRows.GetValueOrDefault(grid).Row : null;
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
                await Task.Delay(100, lifetime.Token);
                await WaitForLoginFrameAsync();
                await WaitForLoginFrameAsync();
                if (element.Bounds != bounds || !Window.IsActive)
                    throw new InvalidOperationException($"Window moved during {name} comparison.");
                return ReadRowPixels(bounds);
            }

            var direct = await PaintAsync(false);
            var retained = await PaintAsync(true);
            var reference = await PaintAsync(false);
            var changed = 0;
            var max = 0;
            var total = 0L;
            var unstable = 0;
            for (int i = 0; i < direct.Length; i += 4)
            {
                var worst = 0;
                for (int channel = i; channel < i + 3; channel++)
                {
                    if (direct[channel] != reference[channel]) unstable++;
                    var error = Math.Abs(direct[channel] - retained[channel]);
                    total += error;
                    worst = Math.Max(worst, error);
                }
                if (worst != 0) changed++;
                max = Math.Max(max, worst);
            }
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

    private byte[] ReadRowPixels(Rect bounds)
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
            var pixels = new byte[width * height * 4];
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
