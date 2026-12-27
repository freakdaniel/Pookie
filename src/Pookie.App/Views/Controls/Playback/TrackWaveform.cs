using System.Diagnostics;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed class TrackWaveform : Control
{
    private static readonly Color IdleColor = Color.FromRgb(131, 131, 131);
    private static readonly Color PlayedColor = Color.FromRgb(235, 235, 235);
    private readonly AnimationClock colorMotion;
    private readonly AnimationClock revealMotion = new(TimeSpan.FromMilliseconds(620), Easing.Linear);
    private double reveal = 1;
    private bool revealPending;
    private Func<bool>? revealOnce;
    private float[] samples = [], bars = [];
    private int barCount;
    private double[] emphasis = [];
    private byte[] renderedColors = [];
    private double progress;
    private double? hoverPosition;
    private bool hoverPaused;
    private bool playing;
    private bool onArtwork;
    internal bool OnArtwork
    {
        get => onArtwork;
        set { if (onArtwork == value) return; onArtwork = value; rasterDirty = true; InvalidateVisual(); }
    }
    private long colorTimestamp;
    private WriteableBitmap? raster;
    private IImage? image;
    // MewVG replaces a complete texture whenever its source version changes.
    // Once playback starts, advance a few bars without uploading the full wave.
    private const int StripWidth = 256;
    private readonly List<(WriteableBitmap Bitmap, IImage Image)> strips = [];
    private IGraphicsFactory? factory;
    private bool rasterDirty = true;
    private Size rasterSize;
    private double rasterScale;
    // Virtualized rows reuse a bounded number of controls. Keep their pixel
    // storage across detach/rebind; SetSamples invalidates all previous ink.
    internal bool RetainRasterOnDetach { get; set; }
    /// <summary>Raised with the requested fraction of the track, from zero to one</summary>
    public event Action<double>? SeekRequested;
    /// <summary>Whether waveform data is currently bound</summary>
    public bool HasSamples => samples.Length > 0;
    internal bool IsAnimating => colorMotion.IsRunning || revealMotion.IsRunning;
    internal double RevealProgress => reveal;
    /// <summary>Played fraction of the track between zero and one</summary>
    public double Progress
    {
        get => progress;
        set => SetProgress(value, seek: false);
    }

    private void SetProgress(double value, bool seek)
    {
        var next = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        if (progress == next) return;
        progress = next;
        AnimateColors(seek);
    }

    /// <summary>Whether the bound track is actively playing</summary>
    public bool IsPlaying
    {
        get => playing;
        set { if (playing == value) return; playing = value; AnimateColors(); }
    }

    /// <summary>Creates an interactive waveform for the playback timeline</summary>
    public TrackWaveform()
    {
        Background = Color.Transparent;
        Cursor = CursorType.Hand;
        colorMotion = new AnimationClock(TimeSpan.FromSeconds(1), Easing.Linear)
        {
            RepeatCount = -1,
            TickCallback = _ => AdvanceColors()
        };
        revealMotion.TickCallback = value => { reveal = value; InvalidateVisual(); };
        revealMotion.CompletedCallback = () => { reveal = 1; InvalidateVisual(); };
    }

    /// <summary>Binds waveform amplitudes and optionally requests a one-time entrance animation</summary>
    /// <param name="values">Waveform amplitudes in playback order</param>
    /// <param name="revealOnce">Optional predicate allowing the initial reveal animation</param>
    public void SetSamples(float[] values, Func<bool>? revealOnce = null)
    {
        if (ReferenceEquals(samples, values)) return;
        // A new track is explicitly cleared first. Metadata can refresh the
        // current track's samples while its entrance or playback is in progress.
        if (HasSamples && values.Length > 0)
        {
            if (samples.AsSpan().SequenceEqual(values)) return;
            samples = values;
            barCount = 0;
            rasterDirty = true;
            InvalidateVisual();
            return;
        }
        colorMotion.Stop(); revealMotion.Stop();
        if (values.Length == 0) ReleaseStrips();
        // A pooled row can change tracks many times at a fixed width. Keep
        // the buffers but expose no bars to playback until all are refilled.
        samples = values;
        barCount = 0;
        if (values.Length == 0 && !RetainRasterOnDetach)
        {
            bars = []; emphasis = []; renderedColors = [];
        }
        revealPending = values.Length > 0;
        reveal = revealPending ? 0 : 1;
        this.revealOnce = revealPending ? revealOnce : null;
        rasterDirty = true;
        // A recycled row must not inherit the previous track's hover or colors.
        hoverPosition = null;
        InvalidateVisual();
    }

    private double TargetEmphasis(int index)
    {
        var pointer = hoverPaused ? null : hoverPosition;
        var active = playing || pointer != null ? .14 : 0;
        var played = Math.Clamp(progress * barCount - index, 0, 1);
        var hover = pointer is { } point && (index + .5) / barCount <= point ? .625 : 0;
        return Math.Max(active + (1 - active) * played, hover);
    }

    internal void SetHoverPaused(bool paused)
    {
        if (hoverPaused == paused) return;
        hoverPaused = paused;
        if (!paused)
        {
            if (hoverPosition != null) AnimateColors();
            return;
        }

        // Finish overlay effects when the viewport moves. Otherwise a wheel
        // packet starts new color transitions each time a row crosses the pointer.
        var repaint = revealMotion.IsRunning || colorMotion.IsRunning || hoverPosition != null;
        revealMotion.Stop();
        if (!revealPending) reveal = 1;
        if (repaint) SetColorsImmediately();
    }

    private void AnimateColors(bool seek = false)
    {
        // Focusing a partially visible row can scroll it into view just
        // before MouseDown. Suppress incidental hover work, but keep the
        // color transition for the waveform the user actually clicked.
        if (hoverPaused && !seek && !colorMotion.IsRunning)
        {
            SetColorsImmediately();
            return;
        }
        if (barCount > 0 && !colorMotion.IsRunning)
        {
            colorTimestamp = Stopwatch.GetTimestamp();
            colorMotion.Start();
        }
        InvalidateVisual();
    }

    private void SetColorsImmediately()
    {
        colorMotion.Stop();
        for (var index = 0; index < barCount; index++) emphasis[index] = TargetEmphasis(index);
        InvalidateVisual();
    }

    private void AdvanceColors()
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(.05, Stopwatch.GetElapsedTime(colorTimestamp, now).TotalSeconds);
        colorTimestamp = now;
        // Retarget from the displayed color without restarting the clock. Frequent
        // mouse moves and playback ticks preserve the continuity of the transition.
        var blend = 1 - Math.Exp(-dt / .065);
        var settled = true;
        var changed = false;
        for (var index = 0; index < barCount; index++)
        {
            var target = TargetEmphasis(index);
            var previous = BarColor(index).R;
            emphasis[index] += (target - emphasis[index]) * blend;
            if (Math.Abs(target - emphasis[index]) < .002) emphasis[index] = target;
            else settled = false;
            changed |= previous != BarColor(index).R;
        }
        if (settled) colorMotion.Stop();
        if (changed) InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override Size MeasureContent(Size availableSize) => new(0, 68);
    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var next = Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1);
        if (hoverPosition == next) return;
        hoverPosition = next;
        if (!hoverPaused) AnimateColors();
    }
    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverPosition == null) return;
        hoverPosition = null;
        if (!hoverPaused) AnimateColors();
    }
    /// <inheritdoc/>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButton.Left) return;
        var fraction = Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1);
        SetProgress(fraction, seek: true);
        SeekRequested?.Invoke(fraction);
        e.Handled = true;
    }
    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        var bounds = Bounds;
        var upper = bounds.Height * .7;
        var baseline = bounds.Y + upper;
        if (samples.Length == 0)
        {
            context.FillRectangle(new Rect(bounds.X, baseline, bounds.Width, 1), Color.FromRgb(65, 65, 65));
            return;
        }
        if (revealPending)
        {
            revealPending = false;
            // Claim a list row's one-time entrance only when actually painted.
            var animate = revealOnce?.Invoke() ?? true;
            revealOnce = null;
            if (animate && !hoverPaused) revealMotion.Start(); else reveal = 1;
        }
        var count = Math.Clamp((int)Math.Ceiling(bounds.Width / 3), 1, 20000);
        if (barCount != count)
        {
            bars = WaveformData.Resample(samples, count, bars);
            if (emphasis.Length != count)
            {
                emphasis = new double[count];
                renderedColors = new byte[count];
            }
            barCount = count;
            for (var index = 0; index < count; index++) emphasis[index] = TargetEmphasis(index);
            rasterDirty = true;
        }
        var scale = GetDpi() / 96d;
        var width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        var graphics = Application.Current.GraphicsFactory;
        if (raster == null || raster.PixelWidth != width || raster.PixelHeight != pixelHeight || factory != graphics)
        {
            ReleaseRaster(); factory = graphics;
            raster = new WriteableBitmap(width, pixelHeight, clear: false);
            image = OperatingSystem.IsWindows()
                ? BitmapImage.CreatePremultipliedView(graphics, raster)
                : BitmapImage.Create(graphics, raster);
        }
        if (rasterSize != bounds.Size || rasterScale != scale) rasterDirty = true;
        rasterSize = bounds.Size; rasterScale = scale;
        var split = OperatingSystem.IsLinux() && width >= 3 * StripWidth && reveal >= 1 && (playing || progress > 0);
        if (!split && strips.Count != 0) ReleaseStrips();
        var colorsChanged = rasterDirty || (split && strips.Count == 0);
        for (var index = 0; !colorsChanged && index < count; index++) colorsChanged = renderedColors[index] != BarColor(index).R;
        if (colorsChanged)
        {
            using var write = raster.LockForWrite();
            var pixels = write.PixelsBgra32;
            if (rasterDirty) pixels.Clear();
            var (left, right) = DrawBars(pixels, width, pixelHeight, scale);
            if (split) RefreshStrips(graphics, pixels, width, pixelHeight, left, right);
            rasterDirty = false;
        }
        if (split)
        {
            for (int i = 0; i < strips.Count; i++)
            {
                var strip = strips[i];
                context.DrawImage(strip.Image, new Rect(bounds.X + i * StripWidth / scale, bounds.Y,
                    strip.Bitmap.PixelWidth / scale, pixelHeight / scale));
            }
        }
        else if (reveal >= 1)
            context.DrawImage(image!, new Rect(bounds.X, bounds.Y, width / scale, pixelHeight / scale));
        else DrawReveal(context, width, pixelHeight, scale);
    }

    private void RefreshStrips(IGraphicsFactory graphics, ReadOnlySpan<byte> pixels, int width, int pixelHeight, int left, int right)
    {
        if (strips.Count == 0)
        {
            for (int x = 0; x < width; x += StripWidth)
            {
                var bitmap = new WriteableBitmap(Math.Min(StripWidth, width - x), pixelHeight, clear: false);
                strips.Add((bitmap, BitmapImage.Create(graphics, bitmap)));
            }
            left = 0;
            right = width;
        }
        for (int index = left / StripWidth; index * StripWidth < right; index++)
        {
            var bitmap = strips[index].Bitmap;
            bitmap.WritePixels(0, 0, bitmap.PixelWidth, pixelHeight, pixels[(index * StripWidth * 4)..], width * 4);
        }
    }

    private void DrawReveal(IGraphicsContext context, int width, int height, double scale)
    {
        // Animate slices of the existing raster. No waveform reshaping, pixel
        // rewrites or layout passes on animation frames.
        var bounds = Bounds;
        var alpha = context.GlobalAlpha;
        var groups = Math.Min(16, bars.Length);
        context.Save();
        try
        {
            context.IntersectClip(bounds);
            context.GlobalAlpha = alpha * (float)(1 - reveal);
            context.FillRectangle(new Rect(bounds.X, bounds.Y + bounds.Height * .7, bounds.Width, 1), Color.FromRgb(65, 65, 65));
            for (var group = 0; group < groups; group++)
            {
                var delay = groups == 1 ? 0 : group / (double)(groups - 1) * .3;
                var t = Math.Clamp((reveal - delay) / .7, 0, 1);
                if (t <= 0) continue;
                var remaining = t - 1;
                var growth = 1 + 2.25 * remaining * remaining * remaining + 1.25 * remaining * remaining;
                var start = group * bars.Length / groups;
                var end = (group + 1) * bars.Length / groups;
                var pitch = bounds.Width / bars.Length * scale;
                var left = group == 0 ? 0 : (int)Math.Round(start * pitch - scale * .5);
                var right = group == groups - 1 ? width : (int)Math.Round(end * pitch - scale * .5);
                var opacity = Math.Min(1, t * 4);
                context.GlobalAlpha = alpha * (float)(opacity * opacity * (3 - 2 * opacity));
                context.DrawImage(image!, new Rect(bounds.X + left / scale, bounds.Y + bounds.Height * .7 * (1 - growth),
                    (right - left) / scale, height / scale * growth), new Rect(left, 0, right - left, height));
            }
        }
        finally { context.GlobalAlpha = alpha; context.Restore(); }
    }

    private (int Left, int Right) DrawBars(Span<byte> pixels, int width, int pixelHeight, double scale)
    {
        var words = MemoryMarshal.Cast<byte, uint>(pixels);
        var upper = Bounds.Height * .7;
        var lower = Bounds.Height - upper - 1;
        var pitch = Bounds.Width / bars.Length;
        var barWidth = Math.Max(1, pitch - 1);
        var baseline = upper * scale;
        var count = bars.Length;
        int dirtyLeft = width, dirtyRight = 0;
        var premultiplied = OperatingSystem.IsWindows();
        for (var index = 0; index < count; index++)
        {
            var color = BarColor(index);
            if (!rasterDirty && renderedColors[index] == color.R) continue;
            renderedColors[index] = color.R;
            var height = Math.Max(1, Math.Floor(bars[index] * upper));
            var reflection = Math.Max(1, Math.Floor(bars[index] * lower));
            var x = index * pitch * scale;
            var right = x + barWidth * scale;
            dirtyLeft = Math.Min(dirtyLeft, (int)Math.Floor(x));
            dirtyRight = Math.Min(width, (int)Math.Ceiling(right));
            FillBar(words, width, pixelHeight, x, baseline - height * scale, right, baseline, color, premultiplied);
            FillBar(words, width, pixelHeight, x, baseline + scale, right, baseline + (1 + reflection) * scale,
                Color.FromArgb(80, color.R, color.G, color.B), premultiplied);
        }
        return rasterDirty ? (0, width) : (dirtyLeft, dirtyRight);
    }

    private Color BarColor(int index) => (onArtwork ? Color.FromRgb(188, 188, 188) : IdleColor).Lerp(PlayedColor, emphasis[index]);

    private static void FillBar(Span<uint> pixels, int width, int height, double left, double top, double right,
        double bottom, Color color, bool premultiplied)
    {
        var firstY = Math.Max(0, (int)Math.Floor(top));
        var lastY = Math.Min(height, (int)Math.Ceiling(bottom)) - 1;
        if (firstY > lastY) return;
        var lastX = Math.Min(width, (int)Math.Ceiling(right));
        for (var x = Math.Max(0, (int)Math.Floor(left)); x < lastX; x++)
        {
            var columnAlpha = color.A * (Math.Min(x + 1, right) - Math.Max(x, left));
            var firstCoverage = Math.Min(firstY + 1, bottom) - Math.Max(firstY, top);
            pixels[firstY * width + x] = BarPixel(color, columnAlpha * firstCoverage, premultiplied);
            if (firstY == lastY) continue;

            // Only the two end pixels have partial vertical coverage. Reuse
            // one packed BGRA value for the solid part of this column.
            var solid = BarPixel(color, columnAlpha, premultiplied);
            for (var offset = (firstY + 1) * width + x; offset < lastY * width + x; offset += width)
                pixels[offset] = solid;
            var lastCoverage = Math.Min(lastY + 1, bottom) - Math.Max(lastY, top);
            pixels[lastY * width + x] = BarPixel(color, columnAlpha * lastCoverage, premultiplied);
        }
    }

    private static uint BarPixel(Color color, double coverage, bool premultiplied)
    {
        var alpha = (uint)Math.Round(coverage);
        var red = premultiplied ? (color.R * alpha + 127) / 255 : color.R;
        var green = premultiplied ? (color.G * alpha + 127) / 255 : color.G;
        var blue = premultiplied ? (color.B * alpha + 127) / 255 : color.B;
        return alpha << 24 | red << 16 | green << 8 | blue;
    }

    private void ReleaseStrips()
    {
        foreach (var strip in strips) { strip.Image.Dispose(); strip.Bitmap.Dispose(); }
        strips.Clear();
    }

    internal void ReleaseRaster()
    {
        ReleaseStrips();
        image?.Dispose(); image = null;
        raster?.Dispose(); raster = null;
        factory = null; rasterDirty = true;
    }

    /// <inheritdoc/>
    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        if (newRoot == null)
        {
            colorMotion.Stop(); revealMotion.Stop(); revealPending = false; reveal = 1; revealOnce = null;
            hoverPosition = null;
            if (!RetainRasterOnDetach) ReleaseRaster();
        }
    }
    /// <inheritdoc/>
    protected override void OnDispose() { colorMotion.Stop(); revealMotion.Stop(); revealOnce = null; ReleaseRaster(); base.OnDispose(); }
}
