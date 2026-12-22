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
            var captures = sharing.Dialog.SnapshotCaptures;
            var backdrops = sharing.Dialog.BackdropVersion;
            void Frame()
            {
                var now = Stopwatch.GetTimestamp();
                var gap = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
                intervals.Add(gap);
                if (gap > 33.4) Console.WriteLine($"SHARE_SLOW_FRAME gap={gap:F1}ms pose={sharing.Dialog.Pose:F2} track={sharing.Content.TrackReveal:F2} captures={sharing.Dialog.SnapshotCaptures - captures}");
                last = now;
                if (sharing.Content.BodyBounds.IsEmpty) return;
                if (body is { } previous && previous != sharing.Content.BodyBounds)
                    failure ??= "Share resized its body during the opening animation.";
                body = sharing.Content.BodyBounds;
            }
            Window.FrameRendered += Frame;
            double openMs;
            try
            {
                var openStarted = Stopwatch.GetTimestamp();
                sharing.OpenTrack(track);
                openMs = Stopwatch.GetElapsedTime(openStarted).TotalMilliseconds;
                await WaitForLikedLayoutAsync(() => sharing.Dialog.IsOpen && !sharing.Dialog.Running && !sharing.Content.Animating);
            }
            finally { Window.FrameRendered -= Frame; }
            var p95 = intervals.Order().ElementAt(Math.Min(intervals.Count - 1, (int)(intervals.Count * .95)));
            Console.WriteLine($"SHARE_OPEN_PERF attempt={attempt + 1} frames={intervals.Count} open={openMs:F1}ms p95={p95:F1}ms max={intervals.Max():F1}ms captures={sharing.Dialog.SnapshotCaptures - captures} backdrops={sharing.Dialog.BackdropVersion - backdrops}");
            if (failure != null) throw new InvalidOperationException(failure);
            if (!sharing.Dialog.HasGlassBackdrop || !sharing.Dialog.UsesCachedTransition || sharing.Dialog.BackdropVersion - backdrops != 1)
                throw new InvalidOperationException("Share did not reuse a single glass backdrop while opening.");
            if (sharing.Dialog.SnapshotCaptures - captures > 2)
                throw new InvalidOperationException("Plaque reveal recaptured the full modal during its perspective transition.");
            if (p95 > 33.4 || intervals.Max() > 100)
                throw new InvalidOperationException("Share opening exceeded the frame budget.");
            if (attempt == 0) CaptureUiPreview("share-glass");
            var backdrop = sharing.Dialog.BackdropVersion;
            for (var hover = 0; hover < 3; hover++)
            {
                MoveActionPointer(SettingsCenter(sharing.Destinations[hover]));
                await Task.Delay(260, lifetime.Token);
            }
            MoveActionPointer(new(2, 2));
            if (sharing.Dialog.BackdropVersion != backdrop)
                throw new InvalidOperationException("Hover rebuilt Share's static glass backdrop.");
            sharing.Close();
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
        }
        await VerifyShareGlassPixelsAsync(track);
        await VerifyShareResizeAsync(track);
        await VerifyShareGlassHandoffAsync(track);
    }

    private async Task VerifyShareResizeAsync(SoundCloudTrack track)
    {
        var saved = chats.Data.Conversations.ToArray();
        try
        {
            chats.Data.Inbox.ReplaceDialogs([]);
            for (var index = 0; index < 3; index++)
                chats.Data.Inbox.AddMissing(new("share-resize-" + index, new() { Id = 700 + index, Username = "Получатель " + index }, null, true));
            sharing.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Animating);
            var bodyGlass = (GlassCard)VisualTree.Find(sharing.Content, element => element is GlassCard and not PaletteGlassCard)!;
            foreach (var (tab, empty) in new[] { (1, false), (2, false), (0, false), (2, false), (1, false), (0, false),
                (1, true), (2, true), (0, true) })
            {
                if (empty) chats.Data.Inbox.ReplaceDialogs([]);
                var intervals = new List<double>();
                var sizes = new HashSet<double>();
                var previous = Stopwatch.GetTimestamp();
                var wasMoving = false;
                var backdrop = sharing.Dialog.BackdropVersion;
                var reflections = bodyGlass.ReflectionRasterizations;
                var texture = bodyGlass.OpticalImage;
                var paints = sharing.Dialog.OpticalPaints;
                var allocations = sharing.Dialog.OpticalAllocations;
                var lostGlass = false;
                void Frame()
                {
                    if (sharing.Pages.ContentOverlaps) throw new InvalidOperationException("Share painted two tab pages simultaneously.");
                    var now = Stopwatch.GetTimestamp();
                    var moving = sharing.Content.Resizing || sharing.Pages.Animating;
                    if (moving || wasMoving)
                    {
                        intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
                        sizes.Add(Math.Round(sharing.Content.BodyBounds.Height, 2));
                    }
                    previous = now; wasMoving = moving;
                    if (!sharing.Dialog.HasGlassBackdrop) lostGlass = true;
                    if (texture != null && (!ReferenceEquals(texture, bodyGlass.OpticalImage) || !bodyGlass.IsOpticsCurrent))
                        lostGlass = true;
                }
                Window.FrameRendered += Frame;
                try
                {
                    sharing.SelectTab(tab);
                    await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && !sharing.Pages.Animating);
                    await WaitForLoginFrameAsync();
                }
                finally { Window.FrameRendered -= Frame; }
                var p95 = intervals.Order().ElementAt(Math.Min(intervals.Count - 1, (int)(intervals.Count * .95)));
                Console.WriteLine($"SHARE_RESIZE_PERF tab={tab} empty={empty} frames={intervals.Count} sizes={sizes.Count} p95={p95:F1}ms max={intervals.Max():F1}ms backdrops={sharing.Dialog.BackdropVersion - backdrop} reflections={bodyGlass.ReflectionRasterizations - reflections} optical_paints={sharing.Dialog.OpticalPaints - paints} optical_allocations={sharing.Dialog.OpticalAllocations - allocations}");
                if (p95 > 16.7 || intervals.Max() > 50 || sizes.Count < 4 || lostGlass || sharing.Dialog.BackdropVersion != backdrop ||
                    bodyGlass.ReflectionRasterizations != reflections || sharing.Dialog.OpticalAllocations != allocations ||
                    texture != null && sharing.Dialog.OpticalPaints - paints < sizes.Count - 1)
                    throw new InvalidOperationException("Share tab resize rebuilt glass per frame, lost its surface, or exceeded the frame budget.");
            }
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POOKIE_UI_PREVIEW")))
            {
                var captured = false;
                var initial = sharing.Content.BodyBounds.Height;
                void CaptureResize()
                {
                    if (captured || !sharing.Content.Resizing || Math.Abs(sharing.Content.BodyBounds.Height - initial) < 8 ||
                        Math.Abs(sharing.Content.BodyBounds.Height - sharing.Content.TargetBodyHeight) < 8) return;
                    captured = true; CaptureUiPreview("share-tab-resize");
                }
                Window.FrameRendered += CaptureResize;
                try { sharing.SelectTab(2); await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing); }
                finally { Window.FrameRendered -= CaptureResize; }
                if (!captured) throw new InvalidOperationException("Share resize had no intermediate preview frame.");
            }
            sharing.SelectTab(1); await Task.Delay(60, lifetime.Token);
            sharing.SelectTab(2); await Task.Delay(60, lifetime.Token);
            sharing.SelectTab(0);
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && !sharing.Pages.Animating);
            if (sharing.Tab.Value != 0 || !sharing.LinksPanel.IsVisible || sharing.ComposePanel.IsVisible || sharing.EmbedPanel.IsVisible)
                throw new InvalidOperationException("Interrupted Share resize settled on an outdated tab.");
            Console.WriteLine("SHARE_RESIZE_OK: nine tab transitions including empty recipients, retained background/reflection, smooth intermediate sizes and interrupted resize");
        }
        finally { sharing.Close(true); chats.Data.Inbox.ReplaceDialogs(saved); }
    }

    private Color ReadShareGlassPixel(Point point) => ReadDialogGlassPixel(sharing.Dialog, point);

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
        root.Insert(root.Children.ToList().IndexOf(sharing.Dialog), fixture.Row(0));
        Color? before = null;
        void Frame()
        {
            if (before != null || !sharing.Dialog.IsOpen || !sharing.Dialog.Running || sharing.Dialog.Pose < .985 || !sharing.Dialog.HasGlassBackdrop) return;
            before = ReadShareGlassPixel(new(sharing.Content.BodyBounds.X + 128, sharing.Content.BodyBounds.Y + 15));
        }
        try
        {
            await WaitForLoginFrameAsync();
            Window.FrameRendered += Frame;
            sharing.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Animating);
            Window.FrameRendered -= Frame;
            if (before is not { } earlier) throw new InvalidOperationException("No animated glass frame was observed before the live handoff.");
            var after = ReadShareGlassPixel(new(sharing.Content.BodyBounds.X + 128, sharing.Content.BodyBounds.Y + 15));
            var difference = Math.Max(Math.Abs(earlier.R - after.R), Math.Max(Math.Abs(earlier.G - after.G), Math.Abs(earlier.B - after.B)));
            Console.WriteLine($"SHARE_GLASS_HANDOFF before={earlier} after={after} max_delta={difference}");
            if (difference > 3) throw new InvalidOperationException("The opening animation changed its glass background at the live handoff.");
        }
        finally { Window.FrameRendered -= Frame; sharing.Close(true); root.Remove(fixture); fixture.Dispose(); }
    }

    private async Task VerifyShareGlassPixelsAsync(SoundCloudTrack track)
    {
        var root = (Panel)Window.Content!;
        var fixture = new PopupGlassFixture { IsHitTestVisible = false, Split = double.MaxValue };
        root.Insert(root.Children.ToList().IndexOf(sharing.Dialog), fixture.Row(0));
        async Task<Color> Sample(Color color)
        {
            fixture.LeftColor = fixture.RightColor = color; fixture.InvalidateVisual();
            await WaitForLoginFrameAsync();
            sharing.OpenTrack(track);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Animating && sharing.Dialog.HasGlassBackdrop);
            var point = new Point(sharing.Content.BodyBounds.X + 14, sharing.Content.BodyBounds.Center.Y);
            var result = ReadShareGlassPixel(point);
            sharing.Close();
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
            return result;
        }
        try
        {
            var red = await Sample(Color.FromRgb(240, 30, 30));
            var blue = await Sample(Color.FromRgb(30, 30, 240));
            if (red.R - red.B is < 4 or > 20 || blue.B - blue.R is < 4 or > 20)
                throw new InvalidOperationException($"Share matte glass lost its subtle backdrop or allowed too much color through: red={red}, blue={blue}.");
            Console.WriteLine("SHARE_GLASS_OK: background colors reach the glass, one backdrop per opening, stable body, cached standard animation and hover");
        }
        finally { sharing.Close(true); root.Remove(fixture); fixture.Dispose(); }
    }
}
