using System.Text;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using StbImageSharp;
using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly List<WidgetBrowserFixture> widgetBrowsers = [];

    private void PrepareShareWidgetFixture() => sharing.WidgetPreview.BrowserFactory = events =>
    {
        var browser = new WidgetBrowserFixture(events); widgetBrowsers.Add(browser); return browser;
    };

    private async Task VerifyShareWidgetAsync(SoundCloudTrack track)
    {
        // Native visibility can precede the last resize frame now that fades
        // participate in the retained scene instead of appearing at the end.
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && sharing.WidgetPreview.LogicalHeight == 450 &&
            !sharing.Content.Resizing && !sharing.Pages.Animating && sharing.WidgetPreview.ActualHeight > 0);
        var initialVisualHeight = sharing.WidgetPreview.ActualHeight;
        // A 450 DIP preview is 562.5 physical pixels at 125% scale. Test
        // the realized pixel boundary as well as the exact logical size.
        var maximumVisualHeight = Math.Ceiling(450 * Window.DpiScale) / Window.DpiScale;
        var browser = widgetBrowsers[^1];
        var scalesPreview = browser.Height == 450 && browser.Page.Contains("innerHeight / height");
        if (!browser.Page.Contains("api.js") || !browser.PlayerUrl.Contains("auto_play=false") || !scalesPreview ||
            !sharing.WidgetPreview.PlayerUrl!.Contains("%2314abcd") || sharing.EmbedCopy.ActualWidth != 48 || sharing.EmbedCode.Focusable ||
            sharing.Content.BodyBounds.Height <= PlaylistDialogContent.MaximumBodyHeight || initialVisualHeight > maximumVisualHeight + 1e-6 ||
            sharing.EmbedCode.Bounds.Y <= sharing.WidgetPreview.Bounds.Bottom)
            throw new InvalidOperationException($"Widget lost its actual player page, responsive visual preview or single-line code/copy row. " +
                $"script={browser.Page.Contains("api.js")} autoplay={browser.PlayerUrl.Contains("auto_play=false")} scale={scalesPreview} " +
                $"color={sharing.WidgetPreview.PlayerUrl!.Contains("%2314abcd")} codeFocusable={sharing.EmbedCode.Focusable} copyWidth={sharing.EmbedCopy.ActualWidth} " +
                $"body={sharing.Content.BodyBounds.Height} max={PlaylistDialogContent.MaximumBodyHeight} preview={initialVisualHeight} " +
                $"codeY={sharing.EmbedCode.Bounds.Y} previewBottom={sharing.WidgetPreview.Bounds.Bottom}");
        Console.WriteLine($"SHARE_WIDGET_VIEWPORT client={Window.ClientSize.Height:F0} logical=450 visual={initialVisualHeight:F0}");
        var inputFocus = Window.FocusManager.FocusedElement is TextBox or MultiLineTextBox;
        if (inputFocus) throw new InvalidOperationException("Opening Widget activated an input field.");
        await VerifyWidgetColorControlsAsync();
        var savedSize = Window.WindowSize;
        try
        {
            Window.WindowSize = WindowSize.Resizable(1160, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && sharing.WidgetPreview.ActualHeight < initialVisualHeight && sharing.WidgetPreview.NativeVisible);
            if (sharing.Content.BodyBounds.Y < 16 || sharing.Content.BodyBounds.Bottom > Window.ClientSize.Height - 16 ||
                browser.Bounds.Bottom > sharing.EmbedCopy.Bounds.Y || sharing.WidgetPreview.LogicalHeight != 450)
                throw new InvalidOperationException("Visual widget preview overlaps the code row or clips on a small window.");
            CaptureUiPreview("share-widget-small");
        }
        finally
        {
            Window.WindowSize = savedSize;
            await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing && Math.Abs(sharing.WidgetPreview.ActualHeight - initialVisualHeight) < 1 && sharing.WidgetPreview.NativeVisible);
        }
        sharing.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !sharing.Content.Resizing);
        if (browser.Visible && browser.Bounds.X >= 0 || browser.Pauses == 0 || sharing.RecipientSearch.IsFocused || sharing.ComposeText.IsFocused)
            throw new InvalidOperationException("Leaving Widget retained its native view/audio or auto-focused Message.");
        sharing.SelectTab(2);
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible);
        if (sharing.EmbedColor.IsFocused) throw new InvalidOperationException("Returning to Widget focused its color editor.");
        Console.WriteLine("SHARE_WIDGET_OK: native player host, live color/layout settings, full-height visual preview, small-window scaling, single-line code/copy, pause/hide on tab switch and neutral initial focus");
    }

    private async Task VerifyShareWidgetNativeAsync(SoundCloudTrack track)
    {
        sharing.Close(true); await sharing.WidgetPreview.Shutdown;
        var factory = sharing.WidgetPreview.BrowserFactory;
        var builder = sharing.WidgetPreview.PageBuilder;
        try
        {
            sharing.WidgetPreview.BrowserFactory = EmbeddedBrowserFactory.Create;
            var realLink = Environment.GetEnvironmentVariable("POOKIE_WIDGET_REAL_LINK");
            sharing.WidgetPreview.PageBuilder = realLink != null ? EmbeddedWidgetPreview.BuildPage : (_, _, nonce) => "<!doctype html><html><head><style>" + EmbeddedWidgetPreview.ViewportCss +
                "</style></head><body><div id='viewport' style='background:#236bad;color:white;font:20px sans-serif'><h2>Widget native fixture</h2><p>Local browser preview</p></div><script>" +
                "function post(kind,url){const value=JSON.stringify({nonce:'" + nonce + "',kind,url});if(window.chrome?.webview)window.chrome.webview.postMessage(value);else window.webkit.messageHandlers.pookie.postMessage(value);}window.__pookiePause=()=>{};window.__pookieReload=url=>{document.getElementById('viewport').style.background='#18181c';post('paused');setTimeout(()=>{document.getElementById('viewport').style.background='#236bad';post('updated',url);},280);};setTimeout(()=>post('ready'),100);</script></body></html>";
            sharing.OpenTrack(realLink == null ? track : track with { PermalinkUrl = realLink }); sharing.SelectTab(2);
            if (!sharing.WidgetPreview.Loading) throw new InvalidOperationException("Widget did not show its SoundCloud/spinner loader while initializing its browser.");
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.Running && !sharing.Content.Animating && !sharing.Content.Resizing && sharing.WidgetPreview.Loading);
            CaptureUiPreview("share-widget-loading");
            var logo = sharing.WidgetPreview.LoadingLogoBounds; var spinner = sharing.WidgetPreview.LoadingSpinnerBounds;
            if (Math.Abs(spinner.Y - logo.Bottom - 16) > .5 || Math.Abs((logo.Y + spinner.Bottom) / 2 - sharing.WidgetPreview.Bounds.Center.Y) > .5 ||
                Math.Abs(logo.Center.X - sharing.WidgetPreview.Bounds.Center.X) > .5 || Math.Abs(spinner.Center.X - logo.Center.X) > .5)
                throw new InvalidOperationException("Visible SoundCloud mark and spinner are not a centered, tightly spaced loading group.");
            await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && sharing.WidgetPreview.HasSnapshot, 25000);
            if (realLink != null) { await Task.Delay(1800, lifetime.Token); if (!sharing.WidgetPreview.Ready) throw new InvalidOperationException("SoundCloud player failed after READY."); }
            VerifyWidgetRoundedPixels();
            CaptureUiPreview(realLink == null ? "share-widget-native" : "share-widget-soundcloud");
            await ObserveWidgetDesktopPixelsAsync("copy-tooltip", VerifyWidgetCopyTooltipAsync, realLink == null);
            var bounds = sharing.WidgetPreview.Bounds; var player = sharing.WidgetPreview.PlayerUrl;
            await ObserveWidgetDesktopPixelsAsync("popup-open", async () =>
            {
                await sharing.ToggleWidgetColorAsync();
                await WaitForLikedLayoutAsync(() => sharing.WidgetColorPopup?.Reveal == 1);
            }, realLink == null);
            if (sharing.WidgetPreview.NativeVisible || !sharing.WidgetPreview.PopupFrozen || !sharing.WidgetPreview.HasSnapshot ||
                sharing.WidgetPreview.Loading || sharing.WidgetPreview.Bounds != bounds || sharing.WidgetPreview.PlayerUrl != player)
                throw new InvalidOperationException("Actual color popup blanked/reloaded/resized its native player.");
            VerifyWidgetRoundedPixels();
            CaptureUiPreview(realLink == null ? "share-widget-native-color-menu" : "share-widget-soundcloud-color-menu");
            await ObserveWidgetDesktopPixelsAsync("popup-close", async () =>
            {
                RouteShareKey(Key.Escape);
                if (!sharing.WidgetPreview.PopupFrozen) throw new InvalidOperationException("Native player returned before its popup's exit animation.");
                await WaitForLikedLayoutAsync(() => sharing.WidgetColorPopup?.IsVisible == false && sharing.WidgetPreview.NativeVisible);
            }, realLink == null);
            if (!sharing.WidgetPreview.Ready || sharing.WidgetPreview.Loading || sharing.WidgetPreview.Bounds != bounds || sharing.WidgetPreview.PlayerUrl != player)
                throw new InvalidOperationException("Closing the actual color popup restarted or moved its player.");
            Console.WriteLine("WIDGET_POPUP_NATIVE_OK: current native frame retained through in-app popup enter/exit, no player reload, loading flash, geometry change or squared corners");
            await ObserveWidgetDesktopPixelsAsync("preset-refresh", async () =>
            {
                RouteWaveformClick(SettingsCenter(sharing.WidgetSwatches[1].Button));
                await WaitForLikedLayoutAsync(() => !sharing.WidgetPreview.Refreshing && sharing.WidgetPreview.NativeVisible &&
                    sharing.WidgetPreview.PlayerUrl == System.Xml.Linq.XElement.Parse(sharing.EmbedCode.Text).Attribute("src")!.Value);
                // The debounce must have completed, not merely queued the edit.
                await Task.Delay(400, lifetime.Token);
                await WaitForLikedLayoutAsync(() => !sharing.WidgetPreview.Refreshing && sharing.WidgetPreview.NativeVisible);
                if (sharing.WidgetPreview.Loading) throw new InvalidOperationException("Native preset color edit displayed the full loader.");
            }, realLink == null);
            if (realLink != null)
            {
                var swatches = sharing.WidgetColors.ToArray();
                sharing.SetWidgetSwatches([Color.FromRgb(35, 199, 232), Color.FromRgb(211, 41, 184), .. swatches.Skip(2)]);
                foreach (var visual in new[] { false, true })
                {
                    if (visual)
                    {
                        sharing.SetEmbedLayout(true);
                        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && sharing.WidgetPreview.LogicalHeight == 450 &&
                            sharing.WidgetPreview.HasSnapshot, 25000);
                        // READY can precede both artwork and the button fade-in.
                        await Task.Delay(1800, lifetime.Token);
                    }
                    foreach (var index in new[] { 0, 1 })
                    {
                        var selected = sharing.WidgetColors[index];
                        if (!ShareDialog.TryWidgetColor(sharing.EmbedColor.Text, out var previous) || previous == selected)
                            throw new InvalidOperationException("Widget swatches need two distinct colors.");
                        var before = sharing.WidgetPreview.SnapshotPng;
                        var pixels = 0;
                        RouteWaveformClick(SettingsCenter(sharing.WidgetSwatches[index].Button));
                        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && !sharing.WidgetPreview.Refreshing &&
                            sharing.EmbedColor.Text == ShareDialog.WidgetHex(selected) && !before.Equals(sharing.WidgetPreview.SnapshotPng) &&
                            (pixels = WidgetColorPixels(before, previous, selected)) > 100, 25000);
                        if (sharing.WidgetPreview.Loading) throw new InvalidOperationException("Actual color update restarted the host loader.");
                        CaptureUiPreview($"share-widget-color-{(visual ? "visual" : "compact")}-{index}");
                        Console.WriteLine($"WIDGET_RENDERED_COLOR_OK visual={visual} color={ShareDialog.WidgetHex(selected)} pixels={pixels}");
                    }
                }
                sharing.SetWidgetSwatches(swatches);
            }
            await ObserveWidgetDesktopPixelsAsync("overlay-close", async () =>
            { sharing.Close(); await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsOpen); }, realLink == null);
            await WaitForLikedLayoutAsync(() => !sharing.Dialog.IsVisible);
            sharing.Close(true); await sharing.WidgetPreview.Shutdown;
            if (sharing.WidgetPreview.Ready) throw new InvalidOperationException("Native widget engine survived modal closing.");
            Console.WriteLine(realLink == null ? "SHARE_WIDGET_NATIVE_OK: actual platform browser paints an isolated local page, bridges readiness, captures a closing frame and shuts down"
                : "SHARE_WIDGET_SOUNDCLOUD_OK: production host loads the actual SoundCloud player and API, receives widget READY, captures its pixels and shuts down");
        }
        finally
        {
            sharing.Close(true); await sharing.WidgetPreview.Shutdown;
            sharing.WidgetPreview.BrowserFactory = factory; sharing.WidgetPreview.PageBuilder = builder;
        }
    }

    private int WidgetColorPixels(ReadOnlyMemory<byte> before, Color previous, Color selected)
    {
        if (before.IsEmpty || sharing.WidgetPreview.SnapshotPng.IsEmpty) return 0;
        var a = ImageResult.FromMemory(before.ToArray(), ColorComponents.RedGreenBlueAlpha);
        var b = ImageResult.FromMemory(sharing.WidgetPreview.SnapshotPng.ToArray(), ColorComponents.RedGreenBlueAlpha);
        if (a.Width != b.Width || a.Height != b.Height) return 0;
        // SoundCloud shades the play button and blends it over the artwork.
        // On unchanged artwork the RGB difference is the selected color change
        // multiplied by button opacity. An unchanged screenshot must never pass.
        var red = selected.R - previous.R;
        var green = selected.G - previous.G;
        var blue = selected.B - previous.B;
        var lengthSquared = red * red + green * green + blue * blue;
        if (lengthSquared == 0) return 0;
        // Only sample the play control area. Exclude the site's loading
        // strip, bottom waveform and other changes outside the button.
        var visual = sharing.WidgetPreview.LogicalHeight == 450;
        var left = visual ? 0 : a.Width / 4;
        var right = visual ? a.Width / 4 : a.Width * 2 / 3;
        var count = 0;
        for (var y = Math.Max(6, a.Height / 50); y < a.Height / (visual ? 4 : 2); y++)
        for (var x = left; x < right; x++)
        {
            var i = (y * a.Width + x) * 4;
            if (a.Data[i + 3] < 250 || b.Data[i + 3] < 250) continue;
            var r = b.Data[i] - a.Data[i];
            var g = b.Data[i + 1] - a.Data[i + 1];
            var blueDelta = b.Data[i + 2] - a.Data[i + 2];
            var opacity = (r * red + g * green + blueDelta * blue) / (double)lengthSquared;
            if (opacity is >= .35 and <= 1.05 && Math.Abs(r - opacity * red) <= 6 &&
                Math.Abs(g - opacity * green) <= 6 && Math.Abs(blueDelta - opacity * blue) <= 6) count++;
        }
        return count;
    }

    private async Task VerifyWidgetCopyTooltipAsync()
    {
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        MoveActionPointer(new(2, 2));
        await WaitForLoginFrameAsync();
        MoveActionPointer(SettingsCenter(sharing.EmbedCopy));
        await WaitForLikedLayoutAsync(() => tooltipLayer.IsOpen && tooltipLayer.Owner == sharing.EmbedCopy && tooltipLayer.Reveal == 1 && !sharing.WidgetPreview.NativeVisible);
        var overlap = tooltipLayer.SurfaceBounds.Intersect(sharing.WidgetPreview.Bounds);
        if (overlap.Width <= 12 || overlap.Height <= 6) throw new InvalidOperationException("Copy tooltip probe did not overlap the native widget.");
        if (OperatingSystem.IsLinux())
        {
            await Task.Delay(40, lifetime.Token);
            var display = XOpenDisplay(0);
            try
            {
                var pixel = ReadNativeChatVideoPixel(display, new(overlap.X + 5, overlap.Y + 4));
                var surface = MaterialTooltipLayer.Surface;
                if (Math.Abs((int)((pixel >> 16) & 255) - surface.R) > 4 || Math.Abs((int)((pixel >> 8) & 255) - surface.G) > 4 || Math.Abs((int)(pixel & 255) - surface.B) > 4)
                    throw new InvalidOperationException($"Native widget occludes the copy tooltip: #{pixel:x6}.");
            }
            finally { XCloseDisplay(display); }
        }
        CaptureUiPreview("share-widget-copy-tooltip");
        MoveActionPointer(new(2, 2));
        await WaitForLikedLayoutAsync(() => !tooltipLayer.IsVisible && sharing.WidgetPreview.NativeVisible);
        Console.WriteLine("WIDGET_TOOLTIP_NATIVE_OK: copy hint paints above the widget on actual desktop pixels; native presentation resumes after the complete hint fade");
    }

    private async Task VerifyWidgetColorControlsAsync()
    {
        if (VisualTree.Find(sharing.EmbedColorRow, element => element is TextBlock { Text: "Цвет", Foreground: var color } && color == Color.White) == null)
            throw new InvalidOperationException("Widget color caption is not white.");
        if (sharing.EmbedColorRow.Bounds.Y < sharing.EmbedLayout.Bounds.Bottom + 13 || sharing.WidgetSwatches.Count != 5 ||
            Math.Abs(sharing.EmbedLayout.SelectionBounds.X - sharing.EmbedVisualButton.Bounds.X) > .5)
            throw new InvalidOperationException("Widget lost its separate color row or shared segmented selector.");
        var right = sharing.EmbedLayout.SelectionBounds.X;
        var rasterizations = sharing.EmbedLayout.ReflectionRasterizations;
        var label = (TextBlock)VisualTree.Find(sharing.EmbedCompact, element => element is TextBlock)!;
        MoveActionPointer(SettingsCenter(sharing.EmbedCompact)); await Task.Delay(280, lifetime.Token);
        if (sharing.EmbedCompact.Background.A != 0 || label.Foreground != Color.White)
            throw new InvalidOperationException("Inactive mode hover painted a background or failed to brighten its ink.");
        MoveActionPointer(new(2, 2)); await Task.Delay(280, lifetime.Token);
        if (label.Foreground != Color.FromRgb(166, 166, 173)) throw new InvalidOperationException("Inactive mode text did not return to its muted color.");
        RouteWaveformClick(SettingsCenter(sharing.EmbedCompact));
        await Task.Delay(60, lifetime.Token); await WaitForLoginFrameAsync();
        if (!sharing.EmbedLayout.Animating || sharing.EmbedLayout.SelectionBounds.Height >= 40 || sharing.EmbedLayout.SelectionBounds.X >= right || sharing.EmbedLayout.SelectionBounds.X <= sharing.EmbedCompact.Bounds.X)
            throw new InvalidOperationException("Widget mode pill did not animate between its options.");
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && sharing.WidgetPreview.LogicalHeight == 166);
        RouteWaveformClick(SettingsCenter(sharing.EmbedVisualButton));
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && sharing.WidgetPreview.LogicalHeight == 450);
        if (sharing.EmbedLayout.ReflectionRasterizations != rasterizations) throw new InvalidOperationException("Liquid mode switching rebuilt its optical raster.");
        if (!widgetBrowsers[^1].Page.Contains("border-radius:12px") || !widgetBrowsers[^1].Page.Contains("id=\"viewport\"") || sharing.WidgetPreview.CornerRadius != 12)
            throw new InvalidOperationException("Live player and transition frame do not share stable rounded corners.");
        var expected = new[] { Color.FromRgb(220, 35, 55), Color.FromRgb(35, 75, 220), Color.FromRgb(35, 180, 90), Color.FromRgb(230, 190, 30), Color.FromRgb(175, 40, 195) };
        var pixels = new byte[100 * 40 * 4];
        for (var y = 0; y < 40; y++) for (var x = 0; x < 100; x++)
        {
            var color = expected[x < 35 ? 0 : x < 60 ? 1 : x < 80 ? 2 : x < 92 ? 3 : 4]; var offset = (y * 100 + x) * 4;
            pixels[offset] = color.B; pixels[offset + 1] = color.G; pixels[offset + 2] = color.R; pixels[offset + 3] = 255;
        }
        var artwork = ImageSource.FromBgraPixels(100, 40, pixels);
        var colors = ArtworkSwatches.FromArtwork(artwork);
        if (colors.Length != 5 || colors[0] != expected[0] || expected.Any(color => !colors.Contains(color)) ||
            !colors.SequenceEqual(ArtworkSwatches.FromArtwork(artwork)))
            throw new InvalidOperationException("Artwork swatches lost a dominant color, population order or determinism.");
        var before = sharing.EmbedColor.Text;
        sharing.SetWidgetSwatches(colors);
        if (sharing.EmbedColor.Text != before) throw new InvalidOperationException("Late artwork replaced the selected widget color.");
        var presetLoads = widgetBrowsers[^1].Navigations; var presetRefreshes = widgetBrowsers[^1].Refreshes;
        RouteWaveformClick(SettingsCenter(sharing.WidgetSwatches[1].Button));
        if (sharing.EmbedColor.Text != ShareDialog.WidgetHex(colors[1]) || !sharing.WidgetSwatches[1].Swatch.Selected)
            throw new InvalidOperationException("Preset click did not synchronize HEX, picker and selection ring.");
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible && !sharing.WidgetPreview.Refreshing && widgetBrowsers[^1].Refreshes > presetRefreshes);
        if (widgetBrowsers[^1].Navigations != presetLoads || sharing.WidgetPreview.Loading || !sharing.WidgetPreview.HasSnapshot)
            throw new InvalidOperationException("A color preset reloaded the host page or showed the full loading state.");
        var bounds = sharing.WidgetPreview.Bounds; var loads = widgetBrowsers[^1].Navigations;
        if (Math.Abs(sharing.WidgetColorPicker.Bounds.X - sharing.WidgetHexField.Bounds.Right - 2) > .5 ||
            !((MaterialTrackButton)sharing.WidgetColorPicker).IsConnected || sharing.WidgetHexField.Corners.TopRight != 8)
            throw new InvalidOperationException("HEX and palette action lost their connected glass shape.");
        MoveActionPointer(SettingsCenter(sharing.WidgetColorPicker)); await Task.Delay(260, lifetime.Token);
        if (sharing.WidgetColorPicker.Background.A <= 32) throw new InvalidOperationException("Palette action has no glass hover feedback.");
        RouteWaveformClick(SettingsCenter(sharing.WidgetColorPicker));
        await WaitForLikedLayoutAsync(() => sharing.WidgetColorPopup?.Reveal == 1 && !sharing.WidgetPreview.NativeVisible);
        var popup = sharing.WidgetColorPopup!;
        if (popup.FindVisualRoot() != Window || !sharing.WidgetPreview.HasSnapshot || !sharing.WidgetPreview.PopupFrozen ||
            sharing.WidgetPreview.Bounds != bounds || widgetBrowsers[^1].Navigations != loads || sharing.WidgetPreview.Loading ||
            KeyboardFocusFeedback.IsVisible(popup.Spectrum) || popup.SelectedColor != colors[1])
            throw new InvalidOperationException("Opening the in-app color menu reloaded/resized the widget or lost its painted frame.");
        RouteWaveformClick(popup.Spectrum.SpectrumBounds.Center);
        CaptureUiPreview("share-widget-color-picker");
        if (sharing.EmbedColor.Text != ShareDialog.WidgetHex(popup.SelectedColor) || popup.SelectedColor == colors[1])
            throw new InvalidOperationException("Color spectrum did not update the actual widget color.");
        if (!sharing.WidgetPreview.HasSnapshot || sharing.WidgetPreview.Loading)
            throw new InvalidOperationException("Editing a color blanked the widget under its popup.");
        RouteShareKey(Key.Escape);
        if (popup.IsOpen || !sharing.Dialog.IsOpen || !sharing.WidgetPreview.PopupFrozen) throw new InvalidOperationException("Escape closed Share or released the frame before the popup finished closing.");
        await WaitForLikedLayoutAsync(() => !popup.IsVisible);
        sharing.EmbedColor.Text = before;
        await WaitForLikedLayoutAsync(() => sharing.WidgetPreview.NativeVisible);
        CaptureUiPreview("share-widget-colors");
        Console.WriteLine("WIDGET_COLORS_OK: liquid glass pill, connected glass HEX/palette with hover, five artwork families, synchronized HSV/RGB spectrum, in-app popup with a stable native frame and focus/Escape");
    }

    private async Task ObserveWidgetDesktopPixelsAsync(string name, Func<Task> action, bool verify)
    {
        if (!verify || !OperatingSystem.IsLinux()) { await action(); return; }
        Window.Activate(); await WaitForLikedLayoutAsync(() => Window.IsActive);
        await WaitForLoginFrameAsync();
        var display = XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("No X11 display for widget handoff verification.");
        var bounds = sharing.WidgetPreview.Bounds;
        var point = new Point(bounds.X + bounds.Width * .12, bounds.Y + bounds.Height * .8);
        var expected = ReadNativeChatVideoPixel(display, point);
        string? failure = null; var samples = 0;
        void Sample()
        {
            if (!sharing.Dialog.IsOpen || sharing.Dialog.Running) return;
            var actual = ReadNativeChatVideoPixel(display, point); samples++;
            for (var shift = 0; shift <= 16; shift += 8)
                if (Math.Abs((double)((actual >> shift) & 255) - (double)((expected >> shift) & 255)) > 4)
                    failure ??= $"Widget flashed during {name}: actual=#{actual:x6}, expected=#{expected:x6}, visible={sharing.WidgetPreview.NativeVisible}, frozen={sharing.WidgetPreview.PopupFrozen}, refreshing={sharing.WidgetPreview.Refreshing}.";
        }
        using var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(5));
        timer.Tick += Sample; Window.FrameRendered += Sample; timer.Start();
        try { Sample(); await action(); Sample(); }
        finally { timer.Stop(); Window.FrameRendered -= Sample; XCloseDisplay(display); }
        if (failure != null) throw new InvalidOperationException(failure);
        if (samples < 3) throw new InvalidOperationException("Too few native widget pixel samples during " + name);
        Console.WriteLine($"WIDGET_DESKTOP_PIXELS_OK {name}: samples={samples}, continuous native/snapshot pixels #{expected:x6}");
    }

    private void VerifyWidgetRoundedPixels()
    {
        var image = ImageResult.FromMemory(sharing.WidgetPreview.SnapshotPng.ToArray(), ColorComponents.RedGreenBlueAlpha);
        var offset = ((int)(image.Height * .002) * image.Width + (int)(image.Width * .002)) * 4;
        if (Math.Abs(image.Data[offset] - 24) > 3 || Math.Abs(image.Data[offset + 1] - 24) > 3 || Math.Abs(image.Data[offset + 2] - 28) > 3)
            throw new InvalidOperationException("Native browser paints a square player corner instead of the shared rounded viewport.");
        var width = (int)Math.Ceiling(sharing.WidgetPreview.ActualWidth * Window.DpiScale);
        var height = (int)Math.Ceiling(sharing.WidgetPreview.ActualHeight * Window.DpiScale);
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(width, height, Window.DpiScale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(-sharing.WidgetPreview.Bounds.X, -sharing.WidgetPreview.Bounds.Y);
        sharing.WidgetPreview.Render(context); context.EndFrame();
        var cpu = (ICpuPixelSurface)surface; var rgba = cpu.GetReadOnlyPixelSpan();
        if (rgba[cpu.StrideBytes + 7] > 5 || rgba[(height / 2) * cpu.StrideBytes + (width / 2) * 4 + 3] < 250)
            throw new InvalidOperationException("Cached transition image does not preserve the native preview's corner radius.");
        Console.WriteLine("WIDGET_CORNERS_OK: pixel-verified rounded native viewport and clipped cached transition frame");
    }

    private sealed class WidgetBrowserFixture(EmbeddedBrowserEvents events) : IEmbeddedBrowser
    {
        internal Rect Bounds;
        internal bool Visible, Disposed;
        internal int Pauses;
        internal int Navigations;
        internal int Refreshes;
        internal string Page = "";
        internal string PlayerUrl = "";
        internal int Height;
        private string document = "", nonce = "";
        public Task InitializeAsync(nint parent, string profile, string script, bool isolated) => Task.CompletedTask;
        public void Navigate(string url)
        {
            // WebView2 reports the data document as about:blank on Windows.
            document = OperatingSystem.IsWindows() ? "about:blank" : url;
            Navigations++;
            if (!events.Navigate(url, true)) throw new InvalidOperationException("Widget rejected its own host page.");
            if (!events.Navigate("https://w.soundcloud.com/player/?url=fixture", true) || events.Navigate("https://soundcloud.com/unrequested-navigation", true))
                throw new InvalidOperationException("Widget misrouted its iframe or allowed an unsolicited top-level navigation.");
            Page = Encoding.UTF8.GetString(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
            // BuildPage invokes connectPreview with three JSON arguments.
            var start = Page.LastIndexOf(")(", StringComparison.Ordinal);
            var end = Page.LastIndexOf(");", StringComparison.Ordinal);
            if (start < 0 || end <= start + 2) throw new InvalidOperationException("Widget preview invocation missing.");
            using var arguments = JsonDocument.Parse("[" + Page[(start + 2)..end] + "]");
            PlayerUrl = arguments.RootElement[0].GetString()!;
            Height = arguments.RootElement[1].GetInt32();
            nonce = arguments.RootElement[2].GetString()!;
            if (!Guid.TryParseExact(nonce, "N", out _)) throw new InvalidOperationException("Invalid widget preview nonce.");
            events.Message(JsonSerializer.Serialize(new { nonce, kind = "ready" }), document);
        }
        public Task ExecuteAsync(string script)
        {
            if (script.Contains("Pause")) Pauses++;
            if (script.StartsWith("window.__pookieReload?.(", StringComparison.Ordinal))
            {
                Refreshes++; var url = JsonSerializer.Deserialize<string>(script[(script.IndexOf('(') + 1)..^1]);
                events.Message(JsonSerializer.Serialize(new { nonce, kind = "updated", url }), document);
            }
            return Task.CompletedTask;
        }
        public void SetBounds(Rect bounds, double scale) => Bounds = bounds;
        public void SetVisible(bool visible) => Visible = visible;
        public Task<byte[]> CaptureAsync() => Task.FromResult(ArtworkFixtureBitmap(100));
        public void Dispose() { Disposed = true; Visible = false; }
    }
}
