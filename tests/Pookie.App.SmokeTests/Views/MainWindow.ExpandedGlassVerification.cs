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
        VisualTree.Visit(_playerControls.Expanded.Cover, element => { if (element is ExpandedGlassButton button) buttons.Add(button); });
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
                await WaitForLikedLayoutAsync(() => _playerControls.Expanded.QueuedArtwork == null && _playerControls.Expanded.ArtworkFade.ContentOpacity == 0);
                _playerControls.Expanded.GlassBackdrop.Prepare();
                // CPU blur now completes on a worker. Wait before acquiring
                // a GL scope; pixel assertions below still check the real ink.
                await WaitForLikedLayoutAsync(() => _playerControls.Expanded.GlassBackdrop.IsCurrent);
            }
            var bounds = _playerControls.Expanded.Artwork.Bounds;
            using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            // The cover is aligned to device pixels. At 150% its last column in a
            // 1x capture can be only partly covered, darkening the premultiplied sample.
            var scale = Window.DpiScale;
            using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
                (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale), scale));
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(-bounds.X, -bounds.Y);
            if (blur) _playerControls.Expanded.GlassBackdrop.Draw(context, bounds, new CornerRadius(0)); else _playerControls.Expanded.Artwork.Render(context);
            context.EndFrame();
            var cpu = (ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var row = new byte[surface.PixelWidth];
            for (var x = 0; x < row.Length; x++) row[x] = pixels[(surface.PixelHeight / 2) * cpu.StrideBytes + x * 4 + 1];
            return row;
        }
        var raw = await ReadCover(false); var blurred = await ReadCover(true);
        int Edge(byte[] row) => Enumerable.Range(20, row.Length - 40).Max(x => Math.Abs(row[x + 1] - row[x]));
        if (!_playerControls.Expanded.GlassBackdrop.HasBlurredArtwork || Edge(raw) < 20 || Edge(blurred) >= Edge(raw) * .7 ||
            blurred.Max() - blurred.Min() < 25)
            throw new InvalidOperationException($"Fullscreen controls did not blur the artwork: raw edge={Edge(raw)}, blurred edge={Edge(blurred)}.");

        var liked = _social.IsLiked.Value; var reposted = _social.IsReposted.Value; var shuffled = _queue.Shuffle.Value;
        var source = _playerControls.Expanded.Artwork.Source;
        try
        {
            _social.IsLiked.Value = false; _social.IsReposted.Value = false;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[0].GlassCorners.TopRight - 7) < .01 &&
                Math.Abs(feedback[1].GlassCorners.TopLeft - 7) < .01);
            _social.IsLiked.Value = true;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[0].GlassCorners.TopRight - 19) < .01);
            _social.IsReposted.Value = true;
            await WaitForLikedLayoutAsync(() => Math.Abs(feedback[1].GlassCorners.TopLeft - 19) < .01);
            var shuffleButton = buttons.Single(button => button.Content is Image glyph && ReferenceEquals(glyph.Source, Icons.Source("shuffle", Color.White)));
            RouteExpandedPointer(SettingsCenter(shuffleButton));
            RouteWaveformClick(SettingsCenter(shuffleButton));
            await WaitForLikedLayoutAsync(() => _queue.Shuffle.Value != shuffled);
            RouteExpandedPointer(new Point(_playerControls.Expanded.Cover.Bounds.X + 8, _playerControls.Expanded.Cover.Bounds.Y + _playerControls.Expanded.Cover.ActualHeight / 2));
            if (KeyboardFocusFeedback.IsVisible(shuffleButton)) throw new InvalidOperationException("Pointer activation left a keyboard focus cue on glass controls.");

            var replacement = ImageSource.FromBgraPixels(1, 1, [35, 45, 210, 255], hasAlpha: false);
            _artwork.SetPlayerArtwork(replacement, _playbackState.PlayGeneration);
            await WaitForLoginFrameAsync();
            var replaced = await ReadCover(true);
            if (replaced.Max() > 55 || replaced.Min() < 35 || Math.Abs(replaced.Average(value => (double)value) - blurred.Average(value => (double)value)) < 30)
                throw new InvalidOperationException($"Unexpected replacement artwork glass at {_playerControls.Expanded.Artwork.Bounds}, dpi={Window.DpiScale}, " +
                    $"green range={replaced.Min()}..{replaced.Max()}, mean={replaced.Average(value => (double)value)}, " +
                    $"edges={replaced[0]}/{replaced[^1]}, samples={replaced.Length}, previous mean={blurred.Average(value => (double)value)}.");
            _queue.Shuffle.Value = false;
            RouteExpandedPointer(new Point(_playerControls.Expanded.Cover.Bounds.X + 8, _playerControls.Expanded.Cover.Bounds.Y + _playerControls.Expanded.Cover.ActualHeight / 2));
            await WaitForLoginFrameAsync();
            foreach (var brightness in new byte[] { 255, 8 })
            {
                _artwork.SetPlayerArtwork(ImageSource.FromBgraPixels(1, 1, [brightness, brightness, brightness, 255], hasAlpha: false), _playbackState.PlayGeneration);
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
            if (source is ImageSource original) _artwork.SetPlayerArtwork(original, _playbackState.PlayGeneration);
            RouteExpandedPointer(SettingsCenter(feedback[0]));
            await WaitForLikedLayoutAsync(() => ((UIElement)_playerControls.Expanded.Volume.Parent!).Opacity > .999);
            CaptureUiPreview("expanded-glass-feedback");
        }
        finally
        {
            _social.IsLiked.Value = liked; _social.IsReposted.Value = reposted; _queue.Shuffle.Value = shuffled;
            if (source is ImageSource original) _artwork.SetPlayerArtwork(original, _playbackState.PlayGeneration);
            RouteExpandedPointer(new Point(1, 1));
        }
        Console.WriteLine("EXPANDED_GLASS_PIXELS_OK: centered transport, softened cover edges, connected selected feedback, fresh artwork samples and pixel-verified contrast over white/dark covers");
    }
}
