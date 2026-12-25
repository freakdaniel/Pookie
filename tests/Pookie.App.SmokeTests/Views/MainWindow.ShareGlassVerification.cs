using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyShareGlassAsync(SoundCloudTrack track)
    {
        PrepareShareWidgetFixture();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var intervals = new List<double>();
            var last = Stopwatch.GetTimestamp();
            Rect? body = null;
            string? failure = null;
            var captures = _dialogsView.ShareDialog.Dialog.SnapshotCaptures;
            var backdrops = _dialogsView.ShareDialog.Dialog.BackdropVersion;
            void Frame()
            {
                var now = Stopwatch.GetTimestamp();
                var gap = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                intervals.Add(gap);
                if (gap > 33.4) Console.WriteLine($"SHARE_SLOW_FRAME gap={gap:F1}ms pose={_dialogsView.ShareDialog.Dialog.Pose:F2} track={_dialogsView.ShareDialog.Content.TrackReveal:F2} captures={_dialogsView.ShareDialog.Dialog.SnapshotCaptures - captures}");
                last = now;
                if (_dialogsView.ShareDialog.Content.BodyBounds.IsEmpty) return;
                if (body is { } previous && previous != _dialogsView.ShareDialog.Content.BodyBounds)
                    failure ??= "Share resized its body during the opening animation.";
                body = _dialogsView.ShareDialog.Content.BodyBounds;
            }
            Window.FrameRendered += Frame;
            double openMs;
            try
            {
                var openStarted = Stopwatch.GetTimestamp();
                _dialogsView.ShareDialog.OpenTrack(track);
                openMs = Stopwatch.GetElapsedTime(openStarted).TotalMilliseconds;
                await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.Dialog.IsOpen && !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating);
            }
            finally { Window.FrameRendered -= Frame; }
            var p95 = intervals.Order().ElementAt(Math.Min(intervals.Count - 1, (int)(intervals.Count * .95)));
            Console.WriteLine($"SHARE_OPEN_PERF attempt={attempt + 1} frames={intervals.Count} open={openMs:F1}ms p95={p95:F1}ms max={intervals.Max():F1}ms captures={_dialogsView.ShareDialog.Dialog.SnapshotCaptures - captures} backdrops={_dialogsView.ShareDialog.Dialog.BackdropVersion - backdrops}");
            if (failure != null) throw new InvalidOperationException(failure);
            if (!_dialogsView.ShareDialog.Dialog.HasGlassBackdrop || !_dialogsView.ShareDialog.Dialog.UsesCachedTransition || _dialogsView.ShareDialog.Dialog.BackdropVersion - backdrops != 1)
                throw new InvalidOperationException("Share did not reuse a single glass backdrop while opening.");
            if (_dialogsView.ShareDialog.Dialog.SnapshotCaptures - captures > 2)
                throw new InvalidOperationException("Plaque reveal recaptured the full modal during its perspective transition.");
            if (p95 > 33.4 || intervals.Max() > 100)
                throw new InvalidOperationException("Share opening exceeded the frame budget.");
            if (attempt == 0) CaptureUiPreview("share-glass");
            var backdrop = _dialogsView.ShareDialog.Dialog.BackdropVersion;
            for (var hover = 0; hover < 3; hover++)
            {
                MoveActionPointer(SettingsCenter(_dialogsView.ShareDialog.Destinations[hover]));
                await Task.Delay(260, _runtime.Lifetime.Token);
            }
            MoveActionPointer(new(2, 2));
            if (_dialogsView.ShareDialog.Dialog.BackdropVersion != backdrop)
                throw new InvalidOperationException("Hover rebuilt Share's static glass backdrop.");
            _dialogsView.ShareDialog.Close();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
        }
        await VerifyShareGlassPixelsAsync(track);
        await VerifyShareResizeAsync(track);
        await VerifyShareGlassHandoffAsync(track);
    }

    private async Task VerifyShareResizeAsync(SoundCloudTrack track)
    {
        var saved = _chat.Page.Data.Conversations.ToArray();
        try
        {
            _chat.Page.Data.Inbox.ReplaceDialogs([]);
            for (var index = 0; index < 3; index++)
                _chat.Page.Data.Inbox.AddMissing(new("share-resize-" + index, new() { Id = 700 + index, Username = "Получатель " + index }, null, true));
            _dialogsView.ShareDialog.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating);
            var bodyGlass = (GlassCard)VisualTree.Find(_dialogsView.ShareDialog.Content, element => element is GlassCard and not PaletteGlassCard)!;
            foreach (var (tab, empty) in new[] { (1, false), (2, false), (0, false), (2, false), (1, false), (0, false),
                (1, true), (2, true), (0, true) })
            {
                if (empty) _chat.Page.Data.Inbox.ReplaceDialogs([]);
                var intervals = new List<double>();
                var sizes = new HashSet<double>();
                var previous = Stopwatch.GetTimestamp();
                var wasMoving = false;
                var backdrop = _dialogsView.ShareDialog.Dialog.BackdropVersion;
                var reflections = bodyGlass.ReflectionRasterizations;
                var texture = bodyGlass.OpticalImage;
                var paints = _dialogsView.ShareDialog.Dialog.OpticalPaints;
                var allocations = _dialogsView.ShareDialog.Dialog.OpticalAllocations;
                var lostGlass = false;
                void Frame()
                {
                    if (_dialogsView.ShareDialog.Pages.ContentOverlaps) throw new InvalidOperationException("Share painted two tab pages simultaneously.");
                    var now = Stopwatch.GetTimestamp();
                    var moving = _dialogsView.ShareDialog.Content.Resizing || _dialogsView.ShareDialog.Pages.Animating;
                    if (moving || wasMoving)
                    {
                        intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                        sizes.Add(Math.Round(_dialogsView.ShareDialog.Content.BodyBounds.Height, 2));
                    }
                    previous = now; wasMoving = moving;
                    if (!_dialogsView.ShareDialog.Dialog.HasGlassBackdrop) lostGlass = true;
                    if (texture != null && (!ReferenceEquals(texture, bodyGlass.OpticalImage) || !bodyGlass.IsOpticsCurrent))
                        lostGlass = true;
                }
                Window.FrameRendered += Frame;
                try
                {
                    _dialogsView.ShareDialog.SelectTab(tab);
                    await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && !_dialogsView.ShareDialog.Pages.Animating);
                    await WaitForLoginFrameAsync();
                }
                finally { Window.FrameRendered -= Frame; }
                var p95 = intervals.Order().ElementAt(Math.Min(intervals.Count - 1, (int)(intervals.Count * .95)));
                Console.WriteLine($"SHARE_RESIZE_PERF tab={tab} empty={empty} frames={intervals.Count} sizes={sizes.Count} p95={p95:F1}ms max={intervals.Max():F1}ms backdrops={_dialogsView.ShareDialog.Dialog.BackdropVersion - backdrop} reflections={bodyGlass.ReflectionRasterizations - reflections} optical_paints={_dialogsView.ShareDialog.Dialog.OpticalPaints - paints} optical_allocations={_dialogsView.ShareDialog.Dialog.OpticalAllocations - allocations}");
                if (p95 > 16.7 || intervals.Max() > 50 || sizes.Count < 4 || lostGlass || _dialogsView.ShareDialog.Dialog.BackdropVersion != backdrop ||
                    bodyGlass.ReflectionRasterizations != reflections || _dialogsView.ShareDialog.Dialog.OpticalAllocations != allocations ||
                    texture != null && _dialogsView.ShareDialog.Dialog.OpticalPaints - paints < sizes.Count - 1)
                    throw new InvalidOperationException("Share tab resize rebuilt glass per frame, lost its surface, or exceeded the frame budget.");
            }
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POOKIE_UI_PREVIEW")))
            {
                var captured = false;
                var initial = _dialogsView.ShareDialog.Content.BodyBounds.Height;
                void CaptureResize()
                {
                    if (captured || !_dialogsView.ShareDialog.Content.Resizing || Math.Abs(_dialogsView.ShareDialog.Content.BodyBounds.Height - initial) < 8 ||
                        Math.Abs(_dialogsView.ShareDialog.Content.BodyBounds.Height - _dialogsView.ShareDialog.Content.TargetBodyHeight) < 8) return;
                    captured = true; CaptureUiPreview("share-tab-resize");
                }
                Window.FrameRendered += CaptureResize;
                try { _dialogsView.ShareDialog.SelectTab(2); await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing); }
                finally { Window.FrameRendered -= CaptureResize; }
                if (!captured) throw new InvalidOperationException("Share resize had no intermediate preview frame.");
            }
            _dialogsView.ShareDialog.SelectTab(1); await Task.Delay(60, _runtime.Lifetime.Token);
            _dialogsView.ShareDialog.SelectTab(2); await Task.Delay(60, _runtime.Lifetime.Token);
            _dialogsView.ShareDialog.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && !_dialogsView.ShareDialog.Pages.Animating);
            if (_dialogsView.ShareDialog.Tab.Value != 0 || !_dialogsView.ShareDialog.LinksPanel.IsVisible || _dialogsView.ShareDialog.ComposePanel.IsVisible || _dialogsView.ShareDialog.EmbedPanel.IsVisible)
                throw new InvalidOperationException("Interrupted Share resize settled on an outdated tab.");
            Console.WriteLine("SHARE_RESIZE_OK: nine tab transitions including empty recipients, retained background/reflection, smooth intermediate sizes and interrupted resize");
        }
        finally { _dialogsView.ShareDialog.Close(true); _chat.Page.Data.Inbox.ReplaceDialogs(saved); }
    }

    private Color ReadShareGlassPixel(Point point) => ReadDialogGlassPixel(_dialogsView.ShareDialog.Dialog, point);

    // The optical layer is a DXGI texture on Direct2D. Read back the
    // composited pixel instead of painting that texture into a software DC.
    private IRenderSurface CreateGlassProbeSurface() => Window.GraphicsFactory.CreateSurface(OperatingSystem.IsWindows()
        ? RenderSurfaceDescriptor.FilterIntermediate(4, 4, 1)
        : RenderSurfaceDescriptor.CpuPixels(4, 4, 1));

    private Color ReadDialogGlassPixel(ModalDialog dialog, Point point)
    {
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = CreateGlassProbeSurface();
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(2 - point.X, 2 - point.Y);
        dialog.Render(context); context.EndFrame();
        var cpu = (ICpuPixelSurface)surface; var pixels = cpu.GetReadOnlyPixelSpan(); var offset = 2 * cpu.StrideBytes + 8;
        return Color.FromRgb(pixels[offset + 2], pixels[offset + 1], pixels[offset]);
    }

    private async Task VerifyShareGlassHandoffAsync(SoundCloudTrack track)
    {
        var root = (Panel)Window.Content!;
        var fixture = new PopupGlassFixture { IsHitTestVisible = false, Split = double.MaxValue,
            LeftColor = Color.FromRgb(240, 30, 30) };
        root.Insert(root.Children.ToList().IndexOf(_dialogsView.ShareDialog.Dialog), fixture.Row(0));
        Color? before = null;
        void Frame()
        {
            if (before != null || !_dialogsView.ShareDialog.Dialog.IsOpen || !_dialogsView.ShareDialog.Dialog.Running || _dialogsView.ShareDialog.Dialog.Pose < .985 || !_dialogsView.ShareDialog.Dialog.HasGlassBackdrop) return;
            before = ReadShareGlassPixel(new(_dialogsView.ShareDialog.Content.BodyBounds.X + 128, _dialogsView.ShareDialog.Content.BodyBounds.Y + 15));
        }
        try
        {
            await WaitForLoginFrameAsync();
            Window.FrameRendered += Frame;
            _dialogsView.ShareDialog.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating);
            Window.FrameRendered -= Frame;
            if (before is not { } earlier) throw new InvalidOperationException("No animated glass frame was observed before the live handoff.");
            var after = ReadShareGlassPixel(new(_dialogsView.ShareDialog.Content.BodyBounds.X + 128, _dialogsView.ShareDialog.Content.BodyBounds.Y + 15));
            var difference = Math.Max(Math.Abs(earlier.R - after.R), Math.Max(Math.Abs(earlier.G - after.G), Math.Abs(earlier.B - after.B)));
            Console.WriteLine($"SHARE_GLASS_HANDOFF before={earlier} after={after} max_delta={difference}");
            if (difference > 3) throw new InvalidOperationException("The opening animation changed its glass background at the live handoff.");
        }
        finally { Window.FrameRendered -= Frame; _dialogsView.ShareDialog.Close(true); root.Remove(fixture); fixture.Dispose(); }
    }

    private async Task VerifyShareGlassPixelsAsync(SoundCloudTrack track)
    {
        var root = (Panel)Window.Content!;
        var fixture = new PopupGlassFixture { IsHitTestVisible = false, Split = double.MaxValue };
        root.Insert(root.Children.ToList().IndexOf(_dialogsView.ShareDialog.Dialog), fixture.Row(0));
        async Task<Color> Sample(Color color)
        {
            // The color ends under the middle of the close button. Pixels on
            // the black side can pick it up only through the backdrop blur.
            fixture.Split = Window.ClientSize.Width - 44;
            fixture.LeftColor = color;
            fixture.RightColor = Color.Black;
            fixture.InvalidateVisual();
            await WaitForLoginFrameAsync();
            _dialogsView.ShareDialog.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating && _dialogsView.ShareDialog.Dialog.HasGlassBackdrop);
            var point = new Point(_dialogsView.ShareDialog.Content.BodyBounds.X + 14, _dialogsView.ShareDialog.Content.BodyBounds.Center.Y);
            var result = ReadShareGlassPixel(point);
            var close = _dialogsView.ShareDialog.Dialog.Children.OfType<MaterialTrackButton>().Single();
            var center = close.Bounds.Center;
            var probe = new Point(center.X + 3, center.Y - 11);
            var blurred = ReadShareGlassPixel(probe);
            if (OperatingSystem.IsLinux())
            {
                var pixel = ReadPlaylistEditorPixel(probe);
                var native = Color.FromRgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
                var difference = color.R > color.B ? native.R - native.B : native.B - native.R;
                Console.WriteLine($"CLOSE_BLUR: source={color} offscreen={blurred} native={native}");
                if (difference < 4)
                    throw new InvalidOperationException("The presented close button did not blur the color boundary.");
            }
            var contrast = color.R > color.B ? blurred.R - blurred.B : blurred.B - blurred.R;
            if (Math.Abs(center.X - fixture.Split) > 1 || contrast < 4)
                throw new InvalidOperationException($"Share close button lost its backdrop blur: source={color}, sample={blurred}.");
            _dialogsView.ShareDialog.Close();
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
            return result;
        }
        try
        {
            var red = await Sample(Color.FromRgb(240, 30, 30));
            var blue = await Sample(Color.FromRgb(30, 30, 240));
            if (red.R - red.B is < 4 or > 20 || blue.B - blue.R is < 4 or > 20)
                throw new InvalidOperationException($"Share matte glass lost its subtle backdrop or allowed too much color through: red={red}, blue={blue}.");
            Console.WriteLine("SHARE_GLASS_OK: close button blurs a contrasting edge, background colors reach the glass, one backdrop per opening, stable body, cached standard animation and hover");
        }
        finally { _dialogsView.ShareDialog.Close(true); root.Remove(fixture); fixture.Dispose(); }
    }
}
