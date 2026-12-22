using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.SoundCloud;
using System.Runtime.CompilerServices;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyShellChromeAsync()
    {
        try
        {
#if WINDOWS
            VerifyTextReflow();
#endif
            VerifyBackdropPixelBuffers();
            VerifyBackdropBlurPixels();
            VerifyShadowRasterPixels();
            VerifyGlassCachePixels();
            VerifyGlassHighlightSampling();
            VerifyGlassMotionCache();
            _playback.PollTimer.Stop();
            await _account.ShowWorkspaceAsync();
            _playerControls.PlayerVisible.Value = true;
            _likes.ShowLibraryTracks();
            for (var id = 1; id <= 80; id++)
            {
                var pixels = new byte[32 * 32 * 4];
                Color[] colors = [Color.FromRgb(94, 116, 192), Color.FromRgb(164, 92, 143),
                    Color.FromRgb(58, 155, 146), Color.FromRgb(194, 132, 78)];
                for (var y = 0; y < 32; y++)
                for (var x = 0; x < 32; x++)
                {
                    var color = colors[id % colors.Length].Lerp(Color.FromRgb(35, 31, 49), (x + y) / 75d);
                    var index = (y * 32 + x) * 4;
                    pixels[index] = color.B; pixels[index + 1] = color.G; pixels[index + 2] = color.R; pixels[index + 3] = 255;
                }
                _artwork.Loader.LibraryCoverCache[id] = ImageSource.FromBgraPixels(32, 32, pixels);
            }
            _likes.ReplaceTracks(new(Enumerable.Range(1, 80).Select(id => new SoundCloudTrack {
                Id = id, Title = "Музыка для твоего вечера " + id, Duration = 180000,
                User = new() { Username = "Pookie" } }).ToArray(), null));
            await WaitForLikedLayoutAsync(() => SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000 &&
                _pages.PageContentScroll() is { ViewportHeight: > 100 } && !_shellControls.ShellPageScroll.IsMeasureDirty && Math.Abs(_shellControls.PlayerChrome.ActualHeight - PlayerAppearance.BarHeight) < 1 / Window.DpiScale &&
                _shellControls.ContentBottomFade.Strength == ContentEdgeFade.PlayerOpacity);
            if (ShellAppearance.HeaderSurface != ShellAppearance.Surface || _shellControls.ContentSurface.CornerRadius != 0 ||
                _shellControls.ContentBottomFade.IsHitTestVisible || Math.Abs(_shellControls.ContentBottomFade.Bounds.Bottom - _shellControls.PlayerChrome.Bounds.Y) > 1)
                throw new InvalidOperationException("The resting chrome does not match the square content surface.");
            VerifyTopFadePixels();
            await VerifyHeaderCardsAsync();
            if (OperatingSystem.IsWindows()) await VerifyHeaderFirstScrollPixelsAsync();
            await VerifyShellHistoryFirstPaintAsync();
            if (Environment.GetEnvironmentVariable("POOKIE_SEARCH_ONLY") == "1")
            {
                await VerifySearchScrollingAsync();
                return;
            }
            CaptureUiPreview("shell-chrome-top");
            CheckShellScrollBarBounds();
            await VerifyShellScrollBarDragAsync();
            _shellControls.ShellScroll.SetScrollOffsets(0, 48);
            await WaitForLoginFrameAsync();
            VerifyGpuBlurState();
            VerifyIconRenderTargets();
            CaptureUiPreview("shell-chrome-glass");
            _shellControls.ShellScroll.SetScrollOffsets(0, 460);
            await WaitForLikedLayoutAsync(() => _pages.PageContentScroll()!.Bounds.Y < 1 && _pages.PageContentScroll()!.VerticalOffset > 0);
            var native = _pages.PageContentScroll()!;
            var before = native.VerticalOffset;
            _shellControls.ShellScroll.SetScrollOffsets(0, 520);
            await WaitForLikedLayoutAsync(() => Math.Abs(native.VerticalOffset - before - 60) < 1);
            if (native.CornerRadius != 0 || _shellControls.ContentFrame.Bounds.Y >= 0 || native.Bounds.Bottom > _shellControls.PlayerChrome.Bounds.Y + 1)
                throw new InvalidOperationException("Page scrolling lost the under-header viewport, square clipping or player boundary.");
            CaptureUiPreview("shell-chrome-scrolled");
            var tile = _likes.LikedTiles.Values.Where(item => item.Track != null && item.Cover.Bounds.Y > 200 &&
                item.Cover.Bounds.Y < _shellControls.PlayerChrome.Bounds.Y).OrderByDescending(item => item.Cover.Bounds.Y).First();
            var fadeTrackId = tile.Track!.Id;
            // Every pixel sample must lie over actual artwork. Exact cover/fade
            // center equality is unnecessary and can oscillate with independently
            // rounded grid/scroll positions even when the whole fade is covered.
            bool CoversFade(LikedTrackTile candidate) =>
                candidate.Cover.Bounds.Y + 1 / Window.DpiScale <= _shellControls.ContentBottomFade.Bounds.Y &&
                candidate.Cover.Bounds.Bottom - 1 / Window.DpiScale >= _shellControls.ContentBottomFade.Bounds.Bottom;
            for (var alignment = 0; alignment < 8; alignment++)
            {
                tile = _likes.LikedTiles.Values.Single(item => item.Track?.Id == fadeTrackId);
                var correction = tile.Cover.Bounds.Y + tile.Cover.ActualHeight / 2 -
                    (_shellControls.PlayerChrome.Bounds.Y - ContentEdgeFade.BottomHeight / 2);
                if (_shellControls.ShellPageScroll.IsReady && CoversFade(tile)) break;
                _shellControls.ShellScroll.SetScrollOffsets(0, _shellControls.ShellScroll.VerticalOffset + correction);
                // The outer document and the virtualized grid reconcile their
                // offsets on separate layout passes. Do not apply another
                // correction to the previous frame's cover geometry.
                await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady &&
                    !native.IsMeasureDirty && !native.IsArrangeDirty);
                await WaitForLoginFrameAsync();
            }
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady &&
                _likes.LikedTiles.Values.Any(item => item.Track?.Id == fadeTrackId && CoversFade(item)));
            tile = _likes.LikedTiles.Values.Single(item => item.Track?.Id == fadeTrackId);
            VerifyBottomFadePixels(tile.Cover.Bounds.X + tile.Cover.ActualWidth / 2);
            CaptureUiPreview("shell-chrome-fade-library");
            _shellControls.ShellScroll.SetScrollOffsets(0, SmoothScroll.Maximum(_shellControls.ShellScroll));
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady &&
                Math.Abs(_shellControls.ShellScroll.VerticalOffset - SmoothScroll.Maximum(_shellControls.ShellScroll)) <= 1 / Window.DpiScale + .001 &&
                // ShellPageScroll deliberately tolerates one physical pixel
                // between independently rounded document/list offsets.
                Math.Abs(native.VerticalOffset - SmoothScroll.Maximum(native)) <= 1 / Window.DpiScale + .001 &&
                _likes.LikedTiles.Values.Any(tile => tile.Track?.Id == 80));
            if (_likes.LikedTiles.Values.Single(item => item.Track?.Id == 80).Root.Bounds.Bottom > _shellControls.ContentBottomFade.Bounds.Y + 1)
                throw new InvalidOperationException("The last track cannot scroll clear of the player-edge fade.");
            var wide = VerificationWindowSize(1600, 900);
            if (wide.Width <= 1000 || wide.Height < 680)
                throw new InvalidOperationException("Shell layout verification requires room for both compact and wide windows.");
            foreach (var (width, height) in new[] { (1000, 680), wide })
            {
                Window.WindowSize = WindowSize.Resizable(width, height, minWidth: 1000, minHeight: 680);
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width - width) < 1 / Window.DpiScale && Math.Abs(Window.ClientSize.Height - height) < 1 / Window.DpiScale &&
                    Math.Abs(_shellControls.ShellScroll.ActualWidth - width) < 1 / Window.DpiScale &&
                    Math.Abs(_shellControls.ShellScroll.Bounds.Bottom - _shellControls.PlayerChrome.Bounds.Y) < 1 && !_shellControls.ShellPageScroll.IsMeasureDirty);
                CaptureUiPreview($"shell-chrome-{width}x{height}");
                CheckShellScrollBarBounds();
                VerifyHeaderCardLayout();
                var pageOpacity = _shellControls.ShellScroll.Opacity;
                try
                {
                    _shellControls.ShellScroll.Opacity = 0;
                    await VerifyHeaderSearchLayoutAsync(width);
                }
                finally { _shellControls.ShellScroll.Opacity = pageOpacity; }
            }
            _shellControls.ShellScroll.SetScrollOffsets(0, 320);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset == 320 && !_shellControls.ShellPageScroll.IsArrangeDirty);
            await _navigation.PageCoordinator.OpenAsync(Page.Home);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellScroll.VerticalOffset == 0 &&
                Math.Abs(_shellControls.ContentFrame.ActualWidth - Math.Min(1440, Window.ClientSize.Width)) < 1 / Window.DpiScale && !_shellControls.ContentFrame.IsArrangeDirty &&
                _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) == 0);
            CaptureUiPreview("shell-chrome-home");
            var homeBody = _home.HomeScroll.Content;
            try
            {
                var samplingProbe = new HeaderSamplingProbe().Height(2400);
                _home.HomeScroll.Content = samplingProbe;
                await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000);
                _shellControls.ShellScroll.SetScrollOffsets(0, 500);
                await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && samplingProbe.Bounds.Y < -300 &&
                    Math.Abs(_home.HomeScroll.Bounds.Bottom - _shellControls.PlayerChrome.Bounds.Y) < 1);
                VerifyBottomFadePixels(Window.ClientSize.Width / 2);
                CaptureUiPreview("shell-chrome-fade-home");
                var fadeSamples = new List<double>();
                void SampleFade() => fadeSamples.Add(_shellControls.ContentBottomFade.Strength);
                Window.FrameRendered += SampleFade;
                try
                {
                    _playerControls.PlayerVisible.Value = false;
                    await WaitForLikedLayoutAsync(() => _shellControls.ContentBottomFade.IsVisible && _shellControls.ContentBottomFade.Strength == 1 &&
                        Math.Abs(_shellControls.ContentBottomFade.Bounds.Bottom - Window.ClientSize.Height) < 1);
                    VerifyBottomFadePixels(Window.ClientSize.Width / 2);
                    CheckShellScrollBarBounds();
                    CaptureUiPreview("shell-chrome-fade-without-player");
                    _playerControls.PlayerVisible.Value = true;
                    await WaitForLikedLayoutAsync(() => _shellControls.ContentBottomFade.Strength == ContentEdgeFade.PlayerOpacity &&
                        Math.Abs(_shellControls.PlayerChrome.ActualHeight - PlayerAppearance.BarHeight) < 1 / Window.DpiScale);
                    if (fadeSamples.Distinct().Count(value => value > ContentEdgeFade.PlayerOpacity && value < 1) < 3)
                        throw new InvalidOperationException("The persistent bottom fade skipped its opacity transition when toggling the player.");
                }
                finally { Window.FrameRendered -= SampleFade; }
            }
            finally { _home.HomeScroll.Content = homeBody; _shellControls.ShellScroll.SetScrollOffsets(0, 0); }
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) == 0);
            // The compact connected action remains clickable near its straight inner edge.
            Window.Activate();
            await WaitForLikedLayoutAsync(() => Window.IsActive);
            RouteWaveformClick(new Point(_pages.BackButton.Bounds.Right - 2, _pages.BackButton.Bounds.Y + _pages.BackButton.ActualHeight / 2));
            await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryTracks && _pages.PageScroll.PendingOffset == null &&
                Math.Abs(_shellControls.ShellScroll.VerticalOffset - 320) < 1);
            RouteWaveformPointer(new Point(2, 2));
            await WaitForLoginFrameAsync();
            if (KeyboardFocusFeedback.IsVisible(_pages.BackButton))
                throw new InvalidOperationException("A pointer click left a keyboard focus cue on the history button.");
            await VerifySearchScrollingAsync();
            _playerControls.PlayerVisible.Value = false;
            await WaitForLikedLayoutAsync(() => Math.Abs(_shellControls.ShellScroll.ActualHeight - Window.ClientSize.Height) < 1 &&
                _shellControls.ContentBottomFade.IsVisible && _shellControls.ContentBottomFade.Strength == 1);
            Console.WriteLine($"UI_SHELL_CHROME_OK: three live glass cards, clear gaps over page content, native scrollbar track/hit area below header and full-range dragging, one-to-one scroll, square viewport, pixel-verified compact persistent fade with visible content at player edge, animated opacity, readable final track, 1000x680/{wide.Width}x{wide.Height} bounds, glass search input/dismissal and compact connected history input without a stuck focus cue");
        }
        catch (Exception error)
        {
            VerificationFailure = error; Environment.ExitCode = 1;
            CaptureUiPreview("shell-chrome-failure");
            Console.Error.WriteLine($"UI_SHELL_CHROME_FAILED: offset={_shellControls.ShellScroll.VerticalOffset}, max={SmoothScroll.Maximum(_shellControls.ShellScroll)}, frame={_shellControls.ContentFrame.Bounds}, inner={_pages.PageContentScroll()?.Bounds}, innerOffset={_pages.PageContentScroll()?.VerticalOffset}, innerMax={(_pages.PageContentScroll() is { } failedInner ? SmoothScroll.Maximum(failedInner) : 0)}: " + error);
        }
        finally { Window.Close(); }
    }

    private async Task VerifyShellHistoryFirstPaintAsync()
    {
        var likes = _pages.PageContentScroll()!;
        _shellControls.ShellScroll.SetScrollOffsets(0, 320);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && likes.VerticalOffset > 0);
        var savedLikes = (likes.VerticalOffset, likes.Bounds.Y);
        var homeBody = _home.HomeScroll.Content;
        try
        {
            _home.HomeScroll.Content = new HeaderSamplingProbe().Height(2400);
            await _navigation.PageCoordinator.OpenAsync(Page.Home);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000);
            _shellControls.ShellScroll.SetScrollOffsets(0, 500);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _home.HomeScroll.VerticalOffset > 0);
            var savedHome = (_home.HomeScroll.VerticalOffset, _home.HomeScroll.Bounds.Y);
            Window.Activate();
            await WaitForLikedLayoutAsync(() => Window.IsActive);
            await VerifyHistoryFirstPaintAsync(_pages.BackButton, Page.LibraryTracks, likes, savedLikes);
            await VerifyHistoryFirstPaintAsync(_pages.ForwardButton, Page.Home, _home.HomeScroll, savedHome);
            await _navigation.PageCoordinator.MoveAsync(-1);
        }
        finally { _home.HomeScroll.Content = homeBody; }
        _shellControls.ShellScroll.SetScrollOffsets(0, 0);
        await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && likes.VerticalOffset < 1);
        Console.WriteLine("UI_HISTORY_FIRST_PAINT_OK: back and forward paint the saved viewport on their first frame");
    }

    private async Task VerifyHistoryFirstPaintAsync(Button arrow, Page destination, ScrollViewer inner, (double Offset, double Top) saved)
    {
        var firstPaint = new TaskCompletionSource<(double Offset, double Top)>();
        void Sample()
        {
            if (_navigation.CurrentPage.Value == destination) firstPaint.TrySetResult((inner.VerticalOffset, inner.Bounds.Y));
        }
        Window.FrameRendered += Sample;
        try
        {
            RouteWaveformClick(arrow.Bounds.Center);
            var painted = await firstPaint.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token);
            if (Math.Abs(painted.Offset - saved.Offset) > 1 || Math.Abs(painted.Top - saved.Top) > 1)
                throw new InvalidOperationException($"History painted {destination} at {painted.Offset}/{painted.Top} before restoring {saved.Offset}/{saved.Top}.");
        }
        finally { Window.FrameRendered -= Sample; }
    }

    private void VerifyIconRenderTargets()
    {
        var icon = Icons.View("heart-filled", 24, Color.White);
        icon.Measure(new Size(24, 24)); icon.Arrange(new Rect(0, 0, 24, 24));
        for (var pass = 0; pass < 2; pass++)
        {
            using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(24, 24, 1));
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(Color.Transparent); icon.Render(context); context.EndFrame();
            var cpu = (ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var white = 0;
            for (var y = 0; y < 24; y++)
            for (var x = 0; x < 24; x++)
            {
                var index = y * cpu.StrideBytes + x * 4;
                if (pixels[index] > 200 && pixels[index + 1] > 200 && pixels[index + 2] > 200 && pixels[index + 3] > 200) white++;
            }
            if (white < 50) throw new InvalidOperationException($"Shared icon disappeared across render targets: pass={pass}, white pixels={white}.");
        }
        Console.WriteLine("ICON_RENDER_TARGETS_OK: shared SVG remains visible across separate render targets");
    }

    private sealed class HeaderSamplingProbe : Control
    {
        internal Color Ink = Color.FromRgb(220, 186, 140);
        protected override void OnRender(IGraphicsContext context) => context.FillRectangle(Bounds, Ink);
    }

    private async Task VerifyHeaderFirstScrollPixelsAsync()
    {
        var body = _home.HomeScroll.Content;
        var scene = (Grid)_shellControls.ContentSurface.Child!;
        using var swatch = new HeaderSamplingProbe { Ink = Color.FromRgb(235, 32, 25), IsHitTestVisible = false };
        try
        {
            var fixture = new HeaderSamplingProbe { Ink = ShellAppearance.Surface }.Height(2400);
            _home.HomeScroll.Content = fixture;
            await _navigation.PageCoordinator.OpenAsync(Page.Home);
            await WaitForLikedLayoutAsync(() => _shellControls.ShellPageScroll.IsReady && _shellControls.ShellScroll.VerticalOffset == 0 &&
                SmoothScroll.Maximum(_shellControls.ShellScroll) > 1000);
            var card = _shellControls.StartupHeader.HistoryCard;
            await WaitForLoginFrameAsync();
            var layer = (ShellHeader.BackdropLayer)_shellControls.StartupHeader.Parent!;
            var backdrop = HeaderBackdrop(_shellControls.StartupHeader);
            var dpi = Window.DpiScale;
            using var target = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(4, 4, dpi));
            using var context = Window.GraphicsFactory.CreateContext(target);
            var width = (int)Math.Ceiling(Window.ClientSize.Width * dpi);
            var height = (int)Math.Ceiling(ShellHeader.HeaderHeight * dpi);
            using var headerPixels = Window.GraphicsFactory.CreateSurface(OperatingSystem.IsWindows()
                ? RenderSurfaceDescriptor.FilterIntermediate(width, height, dpi)
                : RenderSurfaceDescriptor.CpuPixels(width, height, dpi));
            using var headerContext = Window.GraphicsFactory.CreateContext(headerPixels);
            var atTop = ReadHistoryCard();
            var uniformChanges = 0;
            var replayChanges = 0;
            foreach (var offset in new[] { 1, 3, 6, 12, 24, 48, 96, 48, 12, 0 })
            {
                await ScrollFrameAsync(offset);
                var pixels = ReadHistoryCard();
                uniformChanges = Math.Max(uniformChanges, ChangedPixels(atTop, pixels));
                replayChanges = Math.Max(replayChanges, ChangedPixels(pixels, ReplayCard()));
            }
            scene.Insert(1, swatch.Height(100).Top().Row(0));
            await WaitForLoginFrameAsync();
            var colored = ReadHistoryCard();
            if (ChangedPixels(atTop, colored) == 0)
                throw new InvalidOperationException("The header glass did not pick up the colored layer behind it.");
            replayChanges = Math.Max(replayChanges, ChangedPixels(colored, ReplayCard()));
            // Only the background changes. The retained capture must observe
            // it in this frame, even when the header geometry is unchanged.
            var version = backdrop.Version;
            swatch.Ink = Color.FromRgb(25, 32, 235);
            swatch.InvalidateVisual();
            await WaitForLoginFrameAsync();
            var blue = ReadHistoryCard();
            if (backdrop.Version <= version || ChangedPixels(colored, blue) == 0)
                throw new InvalidOperationException("The header reused a stale capture after a background-only repaint.");
            replayChanges = Math.Max(replayChanges, ChangedPixels(blue, ReplayCard()));
            if (uniformChanges != 0 || replayChanges != 0)
                throw new InvalidOperationException($"Header glass changed over a flat page or diverged from the page-only replay: uniform={uniformChanges}, replay={replayChanges}.");
            Console.WriteLine("HEADER_FIRST_SCROLL_PIXELS_OK: flat page stable through partial scroll paints, live color matches the page-only replay");

            async Task ScrollFrameAsync(double offset)
            {
                var before = _shellControls.ShellScroll.VerticalOffset;
                var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Frame() => rendered.TrySetResult();
                Window.FrameRendered += Frame;
                try
                {
                    // Keep the scroll's own damage so this also exercises the
                    // partial paints where the old glass can leak into a copy.
                    _shellControls.ShellScroll.SetScrollOffsets(0, offset);
                    if (_shellControls.ShellScroll.VerticalOffset != before)
                        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(5), _runtime.Lifetime.Token);
                }
                finally { Window.FrameRendered -= Frame; }
            }

            byte[] ReplayCard()
            {
                var version = backdrop.Version;
                context.BeginFrame(target);
                try
                {
                    // A translated context forces a replay of the page without
                    // using any pixels from the existing window framebuffer.
                    context.Translate(1, 0);
                    layer.CaptureLiveGlass(context);
                }
                finally { context.EndFrame(); }
                if (backdrop.Version == version) throw new InvalidOperationException("The page-only reference did not capture.");
                return ReadHistoryCard();
            }

            byte[] ReadHistoryCard()
            {
                headerContext.BeginFrame(headerPixels);
                try
                {
                    headerContext.Clear(ShellAppearance.Surface);
                    Window.Content!.Render(headerContext);
                }
                finally { headerContext.EndFrame(); }
                var cpu = (ICpuPixelSurface)headerPixels;
                var pixels = cpu.GetReadOnlyPixelSpan();
                var left = (int)Math.Ceiling(card.Bounds.X * dpi);
                var top = (int)Math.Ceiling(card.Bounds.Y * dpi);
                var width = (int)Math.Floor(card.ActualWidth * dpi) - 1;
                var height = (int)Math.Floor(card.ActualHeight * dpi) - 1;
                var copy = new byte[width * height * 4];
                for (var y = 0; y < height; y++)
                    pixels.Slice((y + top) * cpu.StrideBytes + left * 4, width * 4).CopyTo(copy.AsSpan(y * width * 4));
                return copy;
            }

            static int ChangedPixels(byte[] expected, byte[] actual)
            {
                var changed = 0;
                for (var i = 0; i < actual.Length; i += 4)
                    if (Math.Abs(expected[i] - actual[i]) > 2 || Math.Abs(expected[i + 1] - actual[i + 1]) > 2 ||
                        Math.Abs(expected[i + 2] - actual[i + 2]) > 2) changed++;
                return changed;
            }
        }
        finally
        {
            scene.Remove(swatch);
            _home.HomeScroll.Content = body;
            _likes.ShowLibraryTracks();
        }
        await WaitForLikedLayoutAsync(() => _navigation.CurrentPage.Value == Page.LibraryTracks && _shellControls.ShellPageScroll.IsReady);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glass")]
    private static extern ref LiveGlassBackdrop HeaderBackdrop(ShellHeader header);

    private void VerifyHeaderCardLayout()
    {
        var history = _shellControls.StartupHeader.HistoryCard.Bounds;
        var nav = _shellControls.StartupHeader.NavigationCard.Bounds;
        var account = _shellControls.StartupHeader.AccountCard.Bounds;
        if (history.IsEmpty || nav.IsEmpty || account.IsEmpty || history.Right >= nav.X || nav.Right >= account.X ||
            Math.Abs(nav.Y - _shellControls.StartupHeader.Bounds.Y - 14) > 1 || Math.Abs(history.Y - nav.Y) > 1 || Math.Abs(account.Y - nav.Y) > 1 ||
            Math.Abs(history.Height - nav.Height) > 1 || Math.Abs(nav.Height - account.Height) > 1 ||
            Math.Abs(nav.X + nav.Width / 2 - Window.ClientSize.Width / 2) > 1)
            throw new InvalidOperationException($"The header cards lost their spacing or alignment: {history}, {nav}, {account}.");

        var firstNav = ShellHeader.StateLayerBounds((Button)_shell.TopNavigation.Children[0], Window.DpiScale);
        var lastNav = ShellHeader.StateLayerBounds((Button)_shell.TopNavigation.Children[^1], Window.DpiScale);
        var forward = ShellHeader.StateLayerBounds(_pages.ForwardButton, Window.DpiScale);
        var chats = ShellHeader.StateLayerBounds(this._chat.Page.Inbox.Header.Button, Window.DpiScale);
        var profile = ShellHeader.StateLayerBounds(_shell.ProfileButton, Window.DpiScale);
        VerifyHeaderInset(history, forward, history.Right - forward.Right);
        VerifyHeaderInset(nav, firstNav, firstNav.X - nav.X);
        VerifyHeaderInset(nav, lastNav, nav.Right - lastNav.Right);
        VerifyHeaderInset(account, chats, chats.X - account.X);
        VerifyHeaderInset(account, profile, account.Right - profile.Right);
    }

    private static void VerifyHeaderInset(Rect card, Rect item, double side)
    {
        var top = item.Y - card.Y;
        var bottom = card.Bottom - item.Bottom;
        if (top <= 0 || Math.Abs(side - top) > .001 || Math.Abs(bottom - top) > .001)
            throw new InvalidOperationException($"Header highlight lost its even inset: side={side}, top={top}, bottom={bottom}, card={card}, item={item}.");
    }

    private async Task VerifyHeaderCardsAsync()
    {
        VerifyHeaderCardLayout();
        var cards = new[] { _shellControls.StartupHeader.HistoryCard, _shellControls.StartupHeader.NavigationCard, _shellControls.StartupHeader.AccountCard };
        await WaitForLikedLayoutAsync(() => cards.All(card => card.PopupBackdropPaintVersion > 0));
        if (!OperatingSystem.IsLinux()) return;

        if (cards.Any(card => card.OpticalImage == null || !card.IsOpticsCurrent ||
            !ReferenceEquals(card.OpticalImage, cards[0].OpticalImage)))
            throw new InvalidOperationException("Header glass must share a current shader output.");

        using var fixture = new HeaderSamplingProbe { IsHitTestVisible = false, Ink = ShellAppearance.Surface };
        var scene = (Grid)_shellControls.ContentSurface.Child!;
        scene.Add(fixture.Height(96).Top());
        await WaitForLikedLayoutAsync(() => fixture.ActualWidth > 100 && fixture.ActualHeight > 30);
        await WaitForLoginFrameAsync();
        var nav = _shellControls.StartupHeader.NavigationCard.Bounds;
        var gap = new Point((_shellControls.StartupHeader.HistoryCard.Bounds.Right + nav.X) / 2, nav.Y + 7);
        var inside = new Point(nav.X + nav.Width / 2, gap.Y);
        // A replay into a 4x4 offscreen surface can differ from what
        // reached the window. Read the actual presented X11 pixels.
        var display = XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("No display for the header pixel check.");
        Color Read(Point point)
        {
            var pixel = ReadNativeChatVideoPixel(display, point);
            return Color.FromRgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
        }
        try
        {
            var versions = cards.Select(card => card.PopupBackdropPaintVersion).ToArray();
            fixture.Ink = Color.FromRgb(235, 20, 20); fixture.InvalidateVisual();
            await WaitForLoginFrameAsync();
            if (cards.Where((card, index) => card.PopupBackdropPaintVersion <= versions[index]).Any())
                throw new InvalidOperationException("A header card did not update with the same frame as its background.");
            var clear = Read(gap);
            var red = Read(inside);
            fixture.Ink = Color.FromRgb(20, 20, 235); fixture.InvalidateVisual();
            await WaitForLoginFrameAsync();
            var blue = Read(inside);
            if (clear != Color.FromRgb(235, 20, 20) || red.R < red.B + 20 || blue.B < blue.R + 20)
                throw new InvalidOperationException($"The header painted its gap or lost the live card pixels: fixture={fixture.Bounds} gapAt={gap} nav={nav} dpi={Window.DpiScale}, gap={clear}, red={red}, blue={blue}.");

            var savedPage = _navigation.CurrentPage.Value;
            var savedOffset = _shellControls.ShellScroll.VerticalOffset;
            var savedPreparing = _playbackState.AudioPreparing;
            try
            {
                _playbackState.Controller.Restore(_playbackState.Controller.Status with { Preparing = true });
                RouteSearchTestWheel(_shellControls.ShellScroll.Bounds.Center, -2);
                await WaitForLikedLayoutAsync(_track.TrackScrollInMotion);
                versions = cards.Select(card => card.PopupBackdropPaintVersion).ToArray();
                fixture.Ink = Color.FromRgb(235, 20, 20); fixture.InvalidateVisual();
                await WaitForLoginFrameAsync();
                var scrollingRed = Read(inside);
                if (scrollingRed.R < scrollingRed.B + 20 || cards.Where((card, index) => card.PopupBackdropPaintVersion <= versions[index]).Any())
                    throw new InvalidOperationException("Header glass reused a previous scene while playback was preparing during scroll.");

                // Check the actual X11 surface through motion, reversal and
                // a player-only repaint after the scroll comes to rest.
                CheckRedHeader();
                var samples = 0;
                var moving = 0;
                var previous = _shellControls.ShellScroll.VerticalOffset;
                var failed = 0;
                void SampleFrame()
                {
                    samples++;
                    if (previous != _shellControls.ShellScroll.VerticalOffset) moving++;
                    previous = _shellControls.ShellScroll.VerticalOffset;
                    var raw = ReadNativeChatVideoPixel(display, gap);
                    var lens = ReadNativeChatVideoPixel(display, inside);
                    if ((raw >> 16) < 210 || (lens >> 16) < (lens & 255) + 15) failed++;
                }
                WindowPresentation.FramePresented(Window) += SampleFrame;
                try
                {
                    for (var turn = 0; turn < 24; turn++)
                    {
                        RouteSearchTestWheel(_shellControls.ShellScroll.Bounds.Center, turn % 8 < 4 ? -1 : 1);
                        _playerControls.PlayerPlayButton.InvalidateVisual();
                        await WaitForLoginFrameAsync();
                    }
                    await WaitForLikedLayoutAsync(() => !_track.TrackScrollInMotion());
                }
                finally { WindowPresentation.FramePresented(Window) -= SampleFrame; }
                Console.WriteLine($"SCROLL_FRAME_PIXELS frames={samples} moving={moving} failed={failed}");
                if (moving < 8 || failed != 0)
                    throw new InvalidOperationException("The window lost a header or page sample during wheel movement.");
                _navigation.SmoothScrolls[_shellControls.ShellScroll].Stop();
                var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnFrame() => presented.TrySetResult();
                WindowPresentation.FramePresented(Window) += OnFrame;
                try
                {
                    _playerControls.PlayerPlayButton.InvalidateVisual();
                    await presented.Task.WaitAsync(TimeSpan.FromSeconds(4), _runtime.Lifetime.Token);
                }
                finally { WindowPresentation.FramePresented(Window) -= OnFrame; }
                CheckRedHeader();

                void CheckRedHeader()
                {
                    foreach (var card in cards)
                    {
                        var pixel = ReadNativeChatVideoPixel(display, new Point(card.Bounds.Center.X, card.Bounds.Y + 7));
                        if ((pixel >> 16) < (pixel & 255) + 15)
                            throw new InvalidOperationException($"Header showed a stale window pixel after scroll: {pixel:X6}.");
                    }
                }

                fixture.Ink = Color.FromRgb(20, 20, 235); fixture.InvalidateVisual();
                _navigation.CurrentPage.Value = Page.Track;
                if (HeaderBackdrop(_shellControls.StartupHeader).Ready)
                    throw new InvalidOperationException("Navigation did not retire the previous header backdrop.");
                await WaitForLoginFrameAsync();
                var navigatedBlue = Read(inside);
                if (navigatedBlue.B < navigatedBlue.R + 20)
                    throw new InvalidOperationException("Header glass painted pixels from the page just left.");
            }
            finally
            {
                _playbackState.Controller.Restore(_playbackState.Controller.Status with { Preparing = savedPreparing });
                _navigation.SmoothScrolls[_shellControls.ShellScroll].Stop();
                _navigation.CurrentPage.Value = savedPage;
                _shellControls.ShellScroll.SetScrollOffsets(0, savedOffset);
            }
            Console.WriteLine("HEADER_GLASS_SCROLL_NAV_OK: current-frame glass during playback scroll and across navigation");

            _shellControls.StartupHeader.Opacity = 0;
            await WaitForLoginFrameAsync();
            versions = cards.Select(card => card.PopupBackdropPaintVersion).ToArray();
            fixture.Ink = Color.FromRgb(235, 20, 20); fixture.InvalidateVisual();
            _shellControls.StartupHeader.Opacity = .25;
            await WaitForLoginFrameAsync();
            if (cards.Where((card, index) => card.PopupBackdropPaintVersion <= versions[index]).Any())
                throw new InvalidOperationException("A header card missed the first visible frame of the reveal.");
        }
        finally { XCloseDisplay(display); _shellControls.StartupHeader.Opacity = 1; scene.Remove(fixture); }
        await WaitForLoginFrameAsync();
        Console.WriteLine("HEADER_GLASS_CARDS_OK: separate cards, exact page pixels in the gap, same-frame backdrop changes and first visible reveal frame");
    }

    private async Task VerifyHeaderSearchLayoutAsync(int width)
    {
        var native = OperatingSystem.IsWindows();
        if (native && !ProbeSetWindowPos(Window.Handle, -1, 0, 0, 0, 0, 0x53))
            throw new InvalidOperationException("Could not expose the native search field.");
        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive);
        var navigationFrames = 0;
        var glyphPositions = new List<double>();
        var editorCrossedGlyph = false;
        var glyph = (Image)_shellControls.TopSearchBar.FindVisualChild<Image>()!;
        var searchPixels = new List<(int Center, int Edge)>();
        void SamplePixels()
        {
            if (_shellControls.TopSearchBar.Reveal > 0 && _shell.TopNavigation.Opacity == 0) searchPixels.Add(ReadSearchFill());
        }
        void Sample()
        {
            if (_shell.TopNavigation.Opacity is > 0 and < 1 && _shell.TopNavigationMotion.Transform.M32 < -1)
                navigationFrames++;
            if (_shellControls.TopSearchBar.Reveal <= 0) return;
            var glyphCenter = glyph.TranslatePoint(new Point(glyph.ActualWidth / 2, glyph.ActualHeight / 2), Window);
            glyphPositions.Add(glyphCenter.X);
            if (_shell.TopSearchInput.TranslatePoint(new Point(0, 0), Window).X < glyphCenter.X + glyph.ActualWidth / 2)
                editorCrossedGlyph = true;
        }
        Window.FrameRendered += Sample;
        if (native) WindowPresentation.FramePresented(Window) += SamplePixels;
        try
        {
            var search = (Button)_shell.TopNavigation.Children[^1];
            PressActionPointer(search.Bounds.Center, true);
            PressActionPointer(search.Bounds.Center, false);
            await WaitForLikedLayoutAsync(() => !_shell.TopSearchMotion.IsRunning && _shellControls.TopSearchBar.Reveal == 1 && _shell.TopSearchInput.IsFocused);
            await WaitForLoginFrameAsync();
        }
        finally
        {
            Window.FrameRendered -= Sample;
            if (native) WindowPresentation.FramePresented(Window) -= SamplePixels;
        }
        VerifyTravel(opening: true);
        if (_shell.TopNavigation.IsHitTestVisible || _shell.TopNavigation.Opacity != 0 || !_shellControls.TopSearchBar.IsHitTestVisible)
            throw new InvalidOperationException("The opened search did not take over input from navigation.");
        var openFill = native ? ReadSearchFill().Center : 0;
        _searchState.Query.Value = "Музыка для твоего вечера";
        await WaitForLikedLayoutAsync(() => _shell.TopSearchInput.Text == _searchState.Query.Value);
        var navigation = _shellControls.StartupHeader.NavigationCard.Bounds;
        if (Math.Abs(_pages.BackButton.ActualWidth - 36) > 1 / Window.DpiScale || Math.Abs(_pages.ForwardButton.ActualHeight - 36) > 1 / Window.DpiScale ||
            Math.Abs(_pages.ForwardButton.Bounds.X - _pages.BackButton.Bounds.Right - 2) > 1 ||
            _shellControls.TopSearchBar.Bounds.X <= _pages.ForwardButton.Bounds.Right || _shellControls.TopSearchBar.Bounds.Right >= _chat.Page.Inbox.Header.Button.Bounds.X ||
            Math.Abs(_shell.TopSearchInput.Bounds.Y + _shell.TopSearchInput.ActualHeight / 2 - (navigation.Y + navigation.Height / 2)) > 1 ||
            _shell.TopSearchInput.Text != _searchState.Query.Value)
            throw new InvalidOperationException("The glass search field overlaps the header actions or lost native input alignment/binding.");
        CaptureUiPreview($"shell-header-search-{width}");
        // A real outside click must still dismiss the field and restore navigation.
        navigationFrames = 0;
        glyphPositions.Clear();
        Window.FrameRendered += Sample;
        if (native) WindowPresentation.FramePresented(Window) += SamplePixels;
        try
        {
            RouteWaveformClick(new Point(2, 2));
            await WaitForLikedLayoutAsync(() => !_shell.TopSearchMotion.IsRunning && _shellControls.TopSearchBar.Reveal == 0 && _shell.TopNavigation.IsHitTestVisible);
        }
        finally
        {
            Window.FrameRendered -= Sample;
            if (native) WindowPresentation.FramePresented(Window) -= SamplePixels;
        }
        VerifyTravel(opening: false);
        if (_shellControls.Searching.Value || _shell.TopNavigation.Opacity != 1 || _shellControls.TopSearchBar.IsHitTestVisible || _searchState.Query.Value.Length != 0 || _shell.TopSearchInput.IsFocused)
            throw new InvalidOperationException("Dismissing glass search left stale text or an invisible input target.");
        if (native && (searchPixels.Count < 4 || searchPixels.Any(pixel =>
            pixel.Center > pixel.Edge + 3 || Math.Max(pixel.Center, pixel.Edge) > openFill + 3) ||
            !searchPixels.Any(pixel => pixel.Edge > pixel.Center + 5)))
            throw new InvalidOperationException($"Search presented a second fill at {width} DIPs. Pixels: " +
                string.Join(", ", searchPixels.Select(pixel => $"{pixel.Center}/{pixel.Edge}")) + $", open={openFill}.");
        if (native) Console.WriteLine($"HEADER_SEARCH_FILL_OK: {searchPixels.Count} presented frames at {width} DIPs");

        void VerifyTravel(bool opening)
        {
            if (editorCrossedGlyph || navigationFrames < 2 || glyphPositions.Distinct().Count() < 4 ||
                (glyphPositions[0] - glyphPositions[^1]) * (opening ? 1 : -1) < 240)
                throw new InvalidOperationException($"Search did not travel across the header while {(opening ? "opening" : "closing")}.");
        }

        (int Center, int Edge) ReadSearchFill()
        {
            if (ProbeDwmFlush() < 0) throw new InvalidOperationException("Could not sample the presented search fill.");
            var card = _shellControls.StartupHeader.NavigationCard.Bounds;
            var dc = ProbeGetDC(0);
            try
            {
                return (Read(card.Center.X - 65), Read(card.Right - 11));
            }
            finally { _ = ProbeReleaseDC(0, dc); }

            int Read(double x)
            {
                var point = Window.ClientToScreen(new Point(x, card.Center.Y - 12));
                var pixel = ProbeGetPixel(dc, (int)Math.Round(point.X), (int)Math.Round(point.Y));
                if (pixel == uint.MaxValue) throw new InvalidOperationException("The search fill is outside the visible window.");
                return (int)(pixel & 255);
            }
        }
    }

    private ScrollBar ShellVerticalBar()
    {
        ScrollBar? result = null;
        ((IVisualTreeHost)_shellControls.ShellScroll).VisitChildren(element =>
        {
            if (element is not ScrollBar { Orientation: Orientation.Vertical } bar) return true;
            result = bar; return false;
        });
        return result ?? throw new InvalidOperationException("The page scrollbar is missing.");
    }

    private void CheckShellScrollBarBounds()
    {
        var bar = ShellVerticalBar();
        var above = new Point(bar.Bounds.X + bar.ActualWidth / 2, _shellControls.ShellScroll.Bounds.Y + ShellHeader.HeaderHeight / 2);
        if (Math.Abs(_shellControls.ShellScroll.ViewportWidth - _shellControls.ShellScroll.ActualWidth) > 1 ||
            Math.Abs(_shellControls.ContentFrame.Bounds.X - (_shellControls.ShellScroll.Bounds.X + (_shellControls.ShellScroll.ActualWidth - _shellControls.ContentFrame.ActualWidth) / 2)) > 1)
            throw new InvalidOperationException("The overlay scrollbar reduced the content width or shifted the centered frame.");
        if (!bar.IsVisible || Math.Abs(bar.Bounds.Y - _shellControls.ShellScroll.Bounds.Y - ShellHeader.HeaderHeight) > 1 ||
            Math.Abs(bar.Bounds.Bottom - _shellControls.ShellScroll.Bounds.Bottom) > 1 || bar.HitTest(above) != null ||
            ReferenceEquals(_shellControls.ShellScroll.HitTest(above), bar) || _shellControls.ShellScroll.Bounds.Y >= _shellControls.StartupHeader.Bounds.Bottom)
            throw new InvalidOperationException($"The page scrollbar overlaps the glass header or shortened the content viewport: bar={bar.Bounds}, viewport={_shellControls.ShellScroll.Bounds}.");
    }

    private async Task VerifyShellScrollBarDragAsync()
    {
        Window.Activate();
        await WaitForLikedLayoutAsync(() => Window.IsActive);
        var bar = ShellVerticalBar();
        var x = bar.Bounds.X + bar.ActualWidth / 2;
        foreach (var down in new[] { true, false })
        {
            var start = new Point(x, down ? bar.Bounds.Y + 8 : bar.Bounds.Bottom - 8);
            var end = new Point(x, down ? bar.Bounds.Bottom - 8 : bar.Bounds.Y + 8);
            try
            {
                RouteWaveformPointer(start); PressActionPointer(start, true);
                await WaitForLikedLayoutAsync(() => bar.IsMouseCaptured);
                RouteActionHeldPointer(end); PressActionPointer(end, false);
                await WaitForLikedLayoutAsync(() => Math.Abs(_shellControls.ShellScroll.VerticalOffset -
                    (down ? SmoothScroll.Maximum(_shellControls.ShellScroll) : 0)) < 1 && !bar.IsMouseCaptured);
            }
            finally { Window.ReleaseMouseCapture(); }
        }
        RouteWaveformPointer(new Point(2, 2));
    }

    private void VerifyTopFadePixels()
    {
        var bounds = _shell.ContentTopFade.Bounds;
        if (!_shellControls.ContentSurface.IsAncestorOf(_shell.ContentTopFade) || _shell.ContentTopFade.IsHitTestVisible ||
            Math.Abs(bounds.Y - _shellControls.ContentSurface.Bounds.Y) > 1 || bounds.Bottom <= _shellControls.StartupHeader.Bounds.Bottom)
            throw new InvalidOperationException("The top fade must cover the content behind the header without intercepting input.");

        var scale = Window.DpiScale;
        using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
            (int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale), scale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.White); context.Translate(-bounds.X, -bounds.Y);
        _shell.ContentTopFade.Render(context); context.EndFrame();
        var cpu = (ICpuPixelSurface)surface;
        var pixels = cpu.GetReadOnlyPixelSpan();
        var top = pixels[4];
        var middle = pixels[(int)(bounds.Height * scale / 2) * cpu.StrideBytes + 4];
        var bottom = pixels[(cpu.PixelHeight - 2) * cpu.StrideBytes + 4];
        if (top > 75 || middle <= top + 45 || bottom < 250)
            throw new InvalidOperationException($"The top fade does not smoothly uncover a light background: {top}, {middle}, {bottom}.");
    }

    private void VerifyBottomFadePixels(double x)
    {
        var original = _shellControls.ContentBottomFade.IsVisible;
        Color[] Read(bool mask)
        {
            _shellControls.ContentBottomFade.IsVisible = mask;
            var scale = Window.DpiScale;
            using var rendering = Window.GraphicsFactory.AcquireBackgroundRenderScope();
            using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
                (int)Math.Ceiling(Window.ClientSize.Width * scale), (int)Math.Ceiling(Window.ClientSize.Height * scale), scale));
            using var context = Window.GraphicsFactory.CreateContext(surface);
            context.BeginFrame(surface); context.Clear(ShellAppearance.Surface); Window.Content!.Render(context); context.EndFrame();
            var cpu = (ICpuPixelSurface)surface;
            var pixels = cpu.GetReadOnlyPixelSpan();
            var colors = new List<Color>();
            foreach (var fraction in new[] { .02, .12, .5, .88, .98 })
            {
                var y = _shellControls.ContentBottomFade.Bounds.Y + _shellControls.ContentBottomFade.ActualHeight * fraction;
                var index = (int)(y * scale) * cpu.StrideBytes + (int)(x * scale) * 4;
                colors.Add(Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]));
            }
            return colors.ToArray();
        }
        try
        {
            var raw = Read(false); var masked = Read(true);
            double Distance(Color color) => Math.Abs(color.R - ShellAppearance.Surface.R) + Math.Abs(color.G - ShellAppearance.Surface.G) + Math.Abs(color.B - ShellAppearance.Surface.B);
            var retained = raw.Select((color, index) => Distance(masked[index]) / Math.Max(1, Distance(color))).ToArray();
            var readableAtPlayer = _playerControls.PlayerVisible.Value ? retained[4] is > .4 and < .65 : retained[4] < .12;
            var middle = _playerControls.PlayerVisible.Value ? retained[2] is > .65 and < .9 : retained[2] is > .3 and < .7;
            if (raw.Any(color => Distance(color) < 35) || retained[0] < .95 || retained[1] < .9 ||
                !middle || !readableAtPlayer || Math.Abs(retained[3] - retained[4]) > .08)
                throw new InvalidOperationException($"The bottom fade does not cover actual content: raw={string.Join(',', raw)}, retained={string.Join(',', retained)}.");
        }
        finally { _shellControls.ContentBottomFade.IsVisible = original; }
    }
}
