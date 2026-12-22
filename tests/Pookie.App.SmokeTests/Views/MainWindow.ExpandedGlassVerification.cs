using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyExpandedGlassAsync()
    {
        VerifyLiquidGlassPixels();
        VerifyLiquidGlassEdgeCoverage();
        var buttons = new List<ExpandedGlassButton>();
        VisualTree.Visit(fullPlayer.Cover, element => { if (element is ExpandedGlassButton button) buttons.Add(button); });
        var feedback = buttons.Where(button => button.IsConnected &&
            (button.SelectionTint == Color.FromRgb(75, 28, 44) || button.SelectionTint == TrackButtons.RepostedSurface))
            .OrderBy(button => button.Bounds.X).ToArray();
        var modes = buttons.Where(button => button.IsConnected && button.SelectionTint == Color.FromRgb(28, 76, 76))
            .OrderBy(button => button.Bounds.X).ToArray();
        if (modes.Length != 2 || Math.Abs(modes[1].Bounds.X - modes[0].Bounds.Right - 2) > 1 ||
            Math.Abs(modes[0].Bounds.Y - modes[1].Bounds.Y) > 1)
            throw new InvalidOperationException("Playback modes did not form a teal connected pair.");
        if (modes.Concat(feedback).Any(button => button.ToolTip != null) ||
            modes.Any(button => TooltipHints.TextFor(button) == null) || feedback.Length != 2 ||
            TooltipHints.TextFor(feedback[0]) == null || TooltipHints.TextFor(feedback[1]) != null)
            throw new InvalidOperationException("Fullscreen controls did not use their assigned app shortcut hints.");
        var transportButtons = buttons.Where(button => button.Height is 42 or 60).ToArray();
        if (transportButtons.Length != 3 || transportButtons.Max(button => button.Bounds.Y + button.ActualHeight / 2) -
            transportButtons.Min(button => button.Bounds.Y + button.ActualHeight / 2) > 1)
            throw new InvalidOperationException("The previous/next controls do not share the play button's vertical center.");
        if (feedback.Length != 2 || feedback.Any(button => button.Height != 38) ||
            Math.Abs(feedback[1].Bounds.X - feedback[0].Bounds.Right - 2) > 1)
            throw new InvalidOperationException("Fullscreen feedback buttons did not form a compact connected pair.");

        // The sharp green ring in the artwork fixture must soften in the actual
        // sampled backdrop; a translucent flat fill cannot satisfy this check.
        async Task<byte[]> ReadCover(bool blur)
        {
            if (blur)
            {
                await WaitForLikedLayoutAsync(() => fullPlayer.QueuedArtwork == null && fullPlayer.ArtworkFade.ContentOpacity == 0);
                fullPlayer.GlassBackdrop.Prepare();
                // CPU blur now completes on a worker. Wait before acquiring
                // a GL scope; pixel assertions below still check the real ink.
                await WaitForLikedLayoutAsync(() => fullPlayer.GlassBackdrop.IsCurrent);
            }
            var bounds = fullPlayer.Artwork.Bounds;
            using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            // The cover is aligned to device pixels. At 150% its last column in a
            // 1x capture can be only partly covered, darkening the premultiplied sample.
            var scale = Window.DpiScale;
            using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
                (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale), scale));
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(-bounds.X, -bounds.Y);
            if (blur) fullPlayer.GlassBackdrop.Draw(context, bounds, new CornerRadius(0)); else fullPlayer.Artwork.Render(context);
            context.EndFrame();
            var cpu = (ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var row = new byte[surface.PixelWidth];
            for (var x = 0; x < row.Length; x++) row[x] = pixels[(surface.PixelHeight / 2) * cpu.StrideBytes + x * 4 + 1];
            return row;
        }
        var raw = await ReadCover(false); var blurred = await ReadCover(true);
        int Edge(byte[] row) => Enumerable.Range(20, row.Length - 40).Max(x => Math.Abs(row[x + 1] - row[x]));
        if (!fullPlayer.GlassBackdrop.HasBlurredArtwork || Edge(raw) < 20 || Edge(blurred) >= Edge(raw) * .7 ||
            blurred.Max() - blurred.Min() < 25)
            throw new InvalidOperationException($"Fullscreen controls did not blur the artwork: raw edge={Edge(raw)}, blurred edge={Edge(blurred)}.");

        var liked = isLiked.Value; var reposted = isReposted.Value; var shuffled = shuffle.Value;
        var source = fullPlayer.Artwork.Source;
        try
        {
            isLiked.Value = false; isReposted.Value = false;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[0].GlassCorners.TopRight - 7) < .01 &&
                Math.Abs(feedback[1].GlassCorners.TopLeft - 7) < .01);
            isLiked.Value = true;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[0].GlassCorners.TopRight - 19) < .01);
            isReposted.Value = true;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[1].GlassCorners.TopLeft - 19) < .01);
            var shuffleButton = buttons.Single(button => button.Content is Image glyph && ReferenceEquals(glyph.Source, Icons.Source("shuffle", Color.White)));
            RouteExpandedPointer(SettingsCenter(shuffleButton));
            RouteWaveformClick(SettingsCenter(shuffleButton));
            await WaitForLikedLayoutAsync(() => shuffle.Value != shuffled);
            RouteExpandedPointer(new Point(fullPlayer.Cover.Bounds.X + 8, fullPlayer.Cover.Bounds.Y + fullPlayer.Cover.ActualHeight / 2));
            if (KeyboardFocusFeedback.IsVisible(shuffleButton)) throw new InvalidOperationException("Pointer activation left a keyboard focus cue on glass controls.");

            var replacement = ImageSource.FromBgraPixels(1, 1, [35, 45, 210, 255], hasAlpha: false);
            SetPlayerArtwork(replacement, playGeneration);
            await WaitForLoginFrameAsync();
            var replaced = await ReadCover(true);
            if (replaced.Max() > 55 || replaced.Min() < 35 || Math.Abs(replaced.Average(value => (double)value) - blurred.Average(value => (double)value)) < 30)
                throw new InvalidOperationException($"Unexpected replacement artwork glass at {fullPlayer.Artwork.Bounds}, dpi={Window.DpiScale}, " +
                    $"green range={replaced.Min()}..{replaced.Max()}, mean={replaced.Average(value => (double)value)}, " +
                    $"edges={replaced[0]}/{replaced[^1]}, samples={replaced.Length}, previous mean={blurred.Average(value => (double)value)}.");
            shuffle.Value = false;
            RouteExpandedPointer(new Point(fullPlayer.Cover.Bounds.X + 8, fullPlayer.Cover.Bounds.Y + fullPlayer.Cover.ActualHeight / 2));
            await WaitForLoginFrameAsync();
            foreach (var brightness in new byte[] { 255, 8 })
            {
                SetPlayerArtwork(ImageSource.FromBgraPixels(1, 1, [brightness, brightness, brightness, 255], hasAlpha: false), playGeneration);
                await WaitForLoginFrameAsync();
                await ReadCover(true);
                var pixels = CaptureSectionButton(shuffleButton);
                var width = (int)Math.Ceiling(shuffleButton.ActualWidth * Window.DpiScale);
                var index = ((int)(shuffleButton.ActualHeight / 2 * Window.DpiScale) * width + (int)(5 * Window.DpiScale)) * 4;
                var painted = Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]);
                double Luminance(Color color)
                {
                    double Linear(byte value) => value / 255d <= .04045 ? value / 255d / 12.92 : Math.Pow((value / 255d + .055) / 1.055, 2.4);
                    return Linear(color.R) * .2126 + Linear(color.G) * .7152 + Linear(color.B) * .0722;
                }
                var contrast = (Luminance(TrackButtons.OnSurface) + .05) / (Luminance(painted) + .05);
                if (contrast < 4.5 || brightness == 255 && painted.R > 115 || brightness == 8 && painted.R > 65)
                    throw new InvalidOperationException($"Glass controls lost contrast on artwork brightness {brightness}: surface={painted}, contrast={contrast:F2}.");
                CaptureUiPreview(brightness == 255 ? "expanded-glass-light" : "expanded-glass-dark");
            }
            if (source is ImageSource original) SetPlayerArtwork(original, playGeneration);
            RouteExpandedPointer(SettingsCenter(feedback[0]));
            await WaitForLikedLayoutAsync(() => ((UIElement)fullPlayer.Volume.Parent!).Opacity > .999);
            CaptureUiPreview("expanded-glass-feedback");
        }
        finally
        {
            isLiked.Value = liked; isReposted.Value = reposted; shuffle.Value = shuffled;
            if (source is ImageSource original) SetPlayerArtwork(original, playGeneration);
            RouteExpandedPointer(new Point(1, 1));
        }
        Console.WriteLine("EXPANDED_GLASS_PIXELS_OK: centered transport, softened cover edges, connected selected feedback, fresh artwork samples and pixel-verified contrast over white/dark covers");
    }
}
