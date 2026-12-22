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

    private void PrepareShareWidgetFixture() => _dialogsView.ShareDialog.WidgetPreview.BrowserFactory = events =>
    {
        var browser = new WidgetBrowserFixture(events); widgetBrowsers.Add(browser); return browser;
    };

    private async Task VerifyShareWidgetAsync(SoundCloudTrack track)
    {
        // Native visibility can precede the last resize frame now that fades
        // participate in the retained scene instead of appearing at the end.
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && _dialogsView.ShareDialog.WidgetPreview.LogicalHeight == 450 &&
            !_dialogsView.ShareDialog.Content.Resizing && !_dialogsView.ShareDialog.Pages.Animating && _dialogsView.ShareDialog.WidgetPreview.ActualHeight > 0);
        var initialVisualHeight = _dialogsView.ShareDialog.WidgetPreview.ActualHeight;
        // A 450 DIP preview is 562.5 physical pixels at 125% scale. Test
        // the realized pixel boundary as well as the exact logical size.
        var maximumVisualHeight = Math.Ceiling(450 * Window.DpiScale) / Window.DpiScale;
        var browser = widgetBrowsers[^1];
        var scalesPreview = browser.Height == 450 && browser.Page.Contains("innerHeight / height");
        if (!browser.Page.Contains("api.js") || !browser.PlayerUrl.Contains("auto_play=false") || !scalesPreview ||
            !_dialogsView.ShareDialog.WidgetPreview.PlayerUrl!.Contains("%2314abcd") || _dialogsView.ShareDialog.EmbedCopy.ActualWidth != 48 || _dialogsView.ShareDialog.EmbedCode.Focusable ||
            _dialogsView.ShareDialog.Content.BodyBounds.Height <= PlaylistDialogContent.MaximumBodyHeight || initialVisualHeight > maximumVisualHeight + 1e-6 ||
            _dialogsView.ShareDialog.EmbedCode.Bounds.Y <= _dialogsView.ShareDialog.WidgetPreview.Bounds.Bottom)
            throw new InvalidOperationException($"Widget lost its actual player page, responsive visual preview or single-line code/copy row. " +
                $"script={browser.Page.Contains("api.js")} autoplay={browser.PlayerUrl.Contains("auto_play=false")} scale={scalesPreview} " +
                $"color={_dialogsView.ShareDialog.WidgetPreview.PlayerUrl!.Contains("%2314abcd")} codeFocusable={_dialogsView.ShareDialog.EmbedCode.Focusable} copyWidth={_dialogsView.ShareDialog.EmbedCopy.ActualWidth} " +
                $"body={_dialogsView.ShareDialog.Content.BodyBounds.Height} max={PlaylistDialogContent.MaximumBodyHeight} preview={initialVisualHeight} " +
                $"codeY={_dialogsView.ShareDialog.EmbedCode.Bounds.Y} previewBottom={_dialogsView.ShareDialog.WidgetPreview.Bounds.Bottom}");
        Console.WriteLine($"SHARE_WIDGET_VIEWPORT client={Window.ClientSize.Height:F0} logical=450 visual={initialVisualHeight:F0}");
        var inputFocus = Window.FocusManager.FocusedElement is TextBox or MultiLineTextBox;
        if (inputFocus) throw new InvalidOperationException("Opening Widget activated an input field.");
        await VerifyWidgetColorControlsAsync();
        var savedSize = Window.WindowSize;
        try
        {
            Window.WindowSize = WindowSize.Resizable(1160, 680, minWidth: 1000, minHeight: 680);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.WidgetPreview.ActualHeight < initialVisualHeight && _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
            if (_dialogsView.ShareDialog.Content.BodyBounds.Y < 16 || _dialogsView.ShareDialog.Content.BodyBounds.Bottom > Window.ClientSize.Height - 16 ||
                browser.Bounds.Bottom > _dialogsView.ShareDialog.EmbedCopy.Bounds.Y || _dialogsView.ShareDialog.WidgetPreview.LogicalHeight != 450)
                throw new InvalidOperationException("Visual widget preview overlaps the code row or clips on a small window.");
            CaptureUiPreview("share-widget-small");
        }
        finally
        {
            Window.WindowSize = savedSize;
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing && Math.Abs(_dialogsView.ShareDialog.WidgetPreview.ActualHeight - initialVisualHeight) < 1 && _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
        }
        _dialogsView.ShareDialog.SelectTab(1);
        await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Content.Resizing);
        if (browser.Visible && browser.Bounds.X >= 0 || browser.Pauses == 0 || _dialogsView.ShareDialog.RecipientSearch.IsFocused || _dialogsView.ShareDialog.ComposeText.IsFocused)
            throw new InvalidOperationException("Leaving Widget retained its native view/audio or auto-focused Message.");
        _dialogsView.ShareDialog.SelectTab(2);
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
        if (_dialogsView.ShareDialog.EmbedColor.IsFocused) throw new InvalidOperationException("Returning to Widget focused its color editor.");
        Console.WriteLine("SHARE_WIDGET_OK: native player host, live color/layout settings, full-height visual preview, small-window scaling, single-line code/copy, pause/hide on tab switch and neutral initial focus");
    }

    private async Task VerifyShareWidgetNativeAsync(SoundCloudTrack track)
    {
        _dialogsView.ShareDialog.Close(true); await _dialogsView.ShareDialog.WidgetPreview.Shutdown;
        var factory = _dialogsView.ShareDialog.WidgetPreview.BrowserFactory;
        var builder = _dialogsView.ShareDialog.WidgetPreview.PageBuilder;
        try
        {
            _dialogsView.ShareDialog.WidgetPreview.BrowserFactory = EmbeddedBrowserFactory.Create;
            var realLink = Environment.GetEnvironmentVariable("POOKIE_WIDGET_REAL_LINK");
            _dialogsView.ShareDialog.WidgetPreview.PageBuilder = realLink != null ? EmbeddedWidgetPreview.BuildPage : (_, _, nonce) => "<!doctype html><html><head><style>" + EmbeddedWidgetPreview.ViewportCss +
                "</style></head><body><div id='viewport' style='background:#236bad;color:white;font:20px sans-serif'><h2>Widget native fixture</h2><p>Local browser preview</p></div><script>" +
                "function post(kind,url){const value=JSON.stringify({nonce:'" + nonce + "',kind,url});if(window.chrome?.webview)window.chrome.webview.postMessage(value);else window.webkit.messageHandlers.pookie.postMessage(value);}window.__pookiePause=()=>{};window.__pookieReload=url=>{document.getElementById('viewport').style.background='#18181c';post('paused');setTimeout(()=>{document.getElementById('viewport').style.background='#236bad';post('updated',url);},280);};setTimeout(()=>post('ready'),100);</script></body></html>";
            _dialogsView.ShareDialog.OpenTrack(realLink == null ? track : track with { PermalinkUrl = realLink }); _dialogsView.ShareDialog.SelectTab(2);
            if (!_dialogsView.ShareDialog.WidgetPreview.Loading) throw new InvalidOperationException("Widget did not show its SoundCloud/spinner loader while initializing its browser.");
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.Running && !_dialogsView.ShareDialog.Content.Animating && !_dialogsView.ShareDialog.Content.Resizing && _dialogsView.ShareDialog.WidgetPreview.Loading);
            CaptureUiPreview("share-widget-loading");
            var logo = _dialogsView.ShareDialog.WidgetPreview.LoadingLogoBounds; var spinner = _dialogsView.ShareDialog.WidgetPreview.LoadingSpinnerBounds;
            if (Math.Abs(spinner.Y - logo.Bottom - 16) > .5 || Math.Abs((logo.Y + spinner.Bottom) / 2 - _dialogsView.ShareDialog.WidgetPreview.Bounds.Center.Y) > .5 ||
                Math.Abs(logo.Center.X - _dialogsView.ShareDialog.WidgetPreview.Bounds.Center.X) > .5 || Math.Abs(spinner.Center.X - logo.Center.X) > .5)
                throw new InvalidOperationException("Visible SoundCloud mark and spinner are not a centered, tightly spaced loading group.");
            await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && _dialogsView.ShareDialog.WidgetPreview.HasSnapshot, 25000);
            if (realLink != null) { await Task.Delay(1800, _runtime.Lifetime.Token); if (!_dialogsView.ShareDialog.WidgetPreview.Ready) throw new InvalidOperationException("SoundCloud player failed after READY."); }
            VerifyWidgetRoundedPixels();
            CaptureUiPreview(realLink == null ? "share-widget-native" : "share-widget-soundcloud");
            await ObserveWidgetDesktopPixelsAsync("copy-tooltip", VerifyWidgetCopyTooltipAsync, realLink == null);
            var bounds = _dialogsView.ShareDialog.WidgetPreview.Bounds; var player = _dialogsView.ShareDialog.WidgetPreview.PlayerUrl;
            await ObserveWidgetDesktopPixelsAsync("popup-open", async () =>
            {
                await _dialogsView.ShareDialog.ToggleWidgetColorAsync();
                await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetColorPopup?.Reveal == 1);
            }, realLink == null);
            if (_dialogsView.ShareDialog.WidgetPreview.NativeVisible || !_dialogsView.ShareDialog.WidgetPreview.PopupFrozen || !_dialogsView.ShareDialog.WidgetPreview.HasSnapshot ||
                _dialogsView.ShareDialog.WidgetPreview.Loading || _dialogsView.ShareDialog.WidgetPreview.Bounds != bounds || _dialogsView.ShareDialog.WidgetPreview.PlayerUrl != player)
                throw new InvalidOperationException("Actual color popup blanked/reloaded/resized its native player.");
            VerifyWidgetRoundedPixels();
            CaptureUiPreview(realLink == null ? "share-widget-native-color-menu" : "share-widget-soundcloud-color-menu");
            await ObserveWidgetDesktopPixelsAsync("popup-close", async () =>
            {
                RouteShareKey(Key.Escape);
                if (!_dialogsView.ShareDialog.WidgetPreview.PopupFrozen) throw new InvalidOperationException("Native player returned before its popup's exit animation.");
                await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetColorPopup?.IsVisible == false && _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
            }, realLink == null);
            if (!_dialogsView.ShareDialog.WidgetPreview.Ready || _dialogsView.ShareDialog.WidgetPreview.Loading || _dialogsView.ShareDialog.WidgetPreview.Bounds != bounds || _dialogsView.ShareDialog.WidgetPreview.PlayerUrl != player)
                throw new InvalidOperationException("Closing the actual color popup restarted or moved its player.");
            Console.WriteLine("WIDGET_POPUP_NATIVE_OK: current native frame retained through in-app popup enter/exit, no player reload, loading flash, geometry change or squared corners");
            await ObserveWidgetDesktopPixelsAsync("preset-refresh", async () =>
            {
                RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.WidgetSwatches[1].Button));
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.WidgetPreview.Refreshing && _dialogsView.ShareDialog.WidgetPreview.NativeVisible &&
                    _dialogsView.ShareDialog.WidgetPreview.PlayerUrl == System.Xml.Linq.XElement.Parse(_dialogsView.ShareDialog.EmbedCode.Text).Attribute("src")!.Value);
                // The debounce must have completed, not merely queued the edit.
                await Task.Delay(400, _runtime.Lifetime.Token);
                await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.WidgetPreview.Refreshing && _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
                if (_dialogsView.ShareDialog.WidgetPreview.Loading) throw new InvalidOperationException("Native preset color edit displayed the full loader.");
            }, realLink == null);
            if (realLink != null)
            {
                var swatches = _dialogsView.ShareDialog.WidgetColors.ToArray();
                _dialogsView.ShareDialog.SetWidgetSwatches([Color.FromRgb(35, 199, 232), Color.FromRgb(211, 41, 184), .. swatches.Skip(2)]);
                foreach (var visual in new[] { false, true })
                {
                    if (visual)
                    {
                        _dialogsView.ShareDialog.SetEmbedLayout(true);
                        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && _dialogsView.ShareDialog.WidgetPreview.LogicalHeight == 450 &&
                            _dialogsView.ShareDialog.WidgetPreview.HasSnapshot, 25000);
                        // READY can precede both artwork and the button fade-in.
                        await Task.Delay(1800, _runtime.Lifetime.Token);
                    }
                    foreach (var index in new[] { 0, 1 })
                    {
                        var selected = _dialogsView.ShareDialog.WidgetColors[index];
                        if (!ShareDialog.TryWidgetColor(_dialogsView.ShareDialog.EmbedColor.Text, out var previous) || previous == selected)
                            throw new InvalidOperationException("Widget swatches need two distinct colors.");
                        var before = _dialogsView.ShareDialog.WidgetPreview.SnapshotPng;
                        var pixels = 0;
                        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.WidgetSwatches[index].Button));
                        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && !_dialogsView.ShareDialog.WidgetPreview.Refreshing &&
                            _dialogsView.ShareDialog.EmbedColor.Text == ShareDialog.WidgetHex(selected) && !before.Equals(_dialogsView.ShareDialog.WidgetPreview.SnapshotPng) &&
                            (pixels = WidgetColorPixels(before, previous, selected)) > 100, 25000);
                        if (_dialogsView.ShareDialog.WidgetPreview.Loading) throw new InvalidOperationException("Actual color update restarted the host loader.");
                        CaptureUiPreview($"share-widget-color-{(visual ? "visual" : "compact")}-{index}");
                        Console.WriteLine($"WIDGET_RENDERED_COLOR_OK visual={visual} color={ShareDialog.WidgetHex(selected)} pixels={pixels}");
                    }
                }
                _dialogsView.ShareDialog.SetWidgetSwatches(swatches);
            }
            await ObserveWidgetDesktopPixelsAsync("overlay-close", async () =>
            { _dialogsView.ShareDialog.Close(); await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsOpen); }, realLink == null);
            await WaitForLikedLayoutAsync(() => !_dialogsView.ShareDialog.Dialog.IsVisible);
            _dialogsView.ShareDialog.Close(true); await _dialogsView.ShareDialog.WidgetPreview.Shutdown;
            if (_dialogsView.ShareDialog.WidgetPreview.Ready) throw new InvalidOperationException("Native widget engine survived modal closing.");
            Console.WriteLine(realLink == null ? "SHARE_WIDGET_NATIVE_OK: actual platform browser paints an isolated local page, bridges readiness, captures a closing frame and shuts down"
                : "SHARE_WIDGET_SOUNDCLOUD_OK: production host loads the actual SoundCloud player and API, receives widget READY, captures its pixels and shuts down");
        }
        finally
        {
            _dialogsView.ShareDialog.Close(true); await _dialogsView.ShareDialog.WidgetPreview.Shutdown;
            _dialogsView.ShareDialog.WidgetPreview.BrowserFactory = factory; _dialogsView.ShareDialog.WidgetPreview.PageBuilder = builder;
        }
    }

    private int WidgetColorPixels(ReadOnlyMemory<byte> before, Color previous, Color selected)
    {
        if (before.IsEmpty || _dialogsView.ShareDialog.WidgetPreview.SnapshotPng.IsEmpty) return 0;
        var a = ImageResult.FromMemory(before.ToArray(), ColorComponents.RedGreenBlueAlpha);
        var b = ImageResult.FromMemory(_dialogsView.ShareDialog.WidgetPreview.SnapshotPng.ToArray(), ColorComponents.RedGreenBlueAlpha);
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
        var visual = _dialogsView.ShareDialog.WidgetPreview.LogicalHeight == 450;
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
        MoveActionPointer(SettingsCenter(_dialogsView.ShareDialog.EmbedCopy));
        await WaitForLikedLayoutAsync(() => _shellControls.TooltipLayer.IsOpen && _shellControls.TooltipLayer.Owner == _dialogsView.ShareDialog.EmbedCopy && _shellControls.TooltipLayer.Reveal == 1 && !_dialogsView.ShareDialog.WidgetPreview.NativeVisible);
        var overlap = _shellControls.TooltipLayer.SurfaceBounds.Intersect(_dialogsView.ShareDialog.WidgetPreview.Bounds);
        if (overlap.Width <= 12 || overlap.Height <= 6) throw new InvalidOperationException("Copy tooltip probe did not overlap the native widget.");
        if (OperatingSystem.IsLinux())
        {
            await Task.Delay(40, _runtime.Lifetime.Token);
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
        await WaitForLikedLayoutAsync(() => !_shellControls.TooltipLayer.IsVisible && _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
        Console.WriteLine("WIDGET_TOOLTIP_NATIVE_OK: copy hint paints above the widget on actual desktop pixels; native presentation resumes after the complete hint fade");
    }

    private async Task VerifyWidgetColorControlsAsync()
    {
        if (VisualTree.Find(_dialogsView.ShareDialog.EmbedColorRow, element => element is TextBlock { Text: "Цвет", Foreground: var color } && color == Color.White) == null)
            throw new InvalidOperationException("Widget color caption is not white.");
        if (_dialogsView.ShareDialog.EmbedColorRow.Bounds.Y < _dialogsView.ShareDialog.EmbedLayout.Bounds.Bottom + 13 || _dialogsView.ShareDialog.WidgetSwatches.Count != 5 ||
            Math.Abs(_dialogsView.ShareDialog.EmbedLayout.SelectionBounds.X - _dialogsView.ShareDialog.EmbedVisualButton.Bounds.X) > .5)
            throw new InvalidOperationException("Widget lost its separate color row or shared segmented selector.");
        var right = _dialogsView.ShareDialog.EmbedLayout.SelectionBounds.X;
        var rasterizations = _dialogsView.ShareDialog.EmbedLayout.ReflectionRasterizations;
        var label = (TextBlock)VisualTree.Find(_dialogsView.ShareDialog.EmbedCompact, element => element is TextBlock)!;
        MoveActionPointer(SettingsCenter(_dialogsView.ShareDialog.EmbedCompact)); await Task.Delay(280, _runtime.Lifetime.Token);
        if (_dialogsView.ShareDialog.EmbedCompact.Background.A != 0 || label.Foreground != Color.White)
            throw new InvalidOperationException("Inactive mode hover painted a background or failed to brighten its ink.");
        MoveActionPointer(new(2, 2)); await Task.Delay(280, _runtime.Lifetime.Token);
        if (label.Foreground != Color.FromRgb(166, 166, 173)) throw new InvalidOperationException("Inactive mode text did not return to its muted color.");
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.EmbedCompact));
        await Task.Delay(60, _runtime.Lifetime.Token); await WaitForLoginFrameAsync();
        if (!_dialogsView.ShareDialog.EmbedLayout.Animating || _dialogsView.ShareDialog.EmbedLayout.SelectionBounds.Height >= 40 || _dialogsView.ShareDialog.EmbedLayout.SelectionBounds.X >= right || _dialogsView.ShareDialog.EmbedLayout.SelectionBounds.X <= _dialogsView.ShareDialog.EmbedCompact.Bounds.X)
            throw new InvalidOperationException("Widget mode pill did not animate between its options.");
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && _dialogsView.ShareDialog.WidgetPreview.LogicalHeight == 166);
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.EmbedVisualButton));
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && _dialogsView.ShareDialog.WidgetPreview.LogicalHeight == 450);
        if (_dialogsView.ShareDialog.EmbedLayout.ReflectionRasterizations != rasterizations) throw new InvalidOperationException("Liquid mode switching rebuilt its optical raster.");
        if (!widgetBrowsers[^1].Page.Contains("border-radius:12px") || !widgetBrowsers[^1].Page.Contains("id=\"viewport\"") || _dialogsView.ShareDialog.WidgetPreview.CornerRadius != 12)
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
        var before = _dialogsView.ShareDialog.EmbedColor.Text;
        _dialogsView.ShareDialog.SetWidgetSwatches(colors);
        if (_dialogsView.ShareDialog.EmbedColor.Text != before) throw new InvalidOperationException("Late artwork replaced the selected widget color.");
        var presetLoads = widgetBrowsers[^1].Navigations; var presetRefreshes = widgetBrowsers[^1].Refreshes;
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.WidgetSwatches[1].Button));
        if (_dialogsView.ShareDialog.EmbedColor.Text != ShareDialog.WidgetHex(colors[1]) || !_dialogsView.ShareDialog.WidgetSwatches[1].Swatch.Selected)
            throw new InvalidOperationException("Preset click did not synchronize HEX, picker and selection ring.");
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible && !_dialogsView.ShareDialog.WidgetPreview.Refreshing && widgetBrowsers[^1].Refreshes > presetRefreshes);
        if (widgetBrowsers[^1].Navigations != presetLoads || _dialogsView.ShareDialog.WidgetPreview.Loading || !_dialogsView.ShareDialog.WidgetPreview.HasSnapshot)
            throw new InvalidOperationException("A color preset reloaded the host page or showed the full loading state.");
        var bounds = _dialogsView.ShareDialog.WidgetPreview.Bounds; var loads = widgetBrowsers[^1].Navigations;
        if (Math.Abs(_dialogsView.ShareDialog.WidgetColorPicker.Bounds.X - _dialogsView.ShareDialog.WidgetHexField.Bounds.Right - 2) > .5 ||
            !((MaterialTrackButton)_dialogsView.ShareDialog.WidgetColorPicker).IsConnected || _dialogsView.ShareDialog.WidgetHexField.Corners.TopRight != 8)
            throw new InvalidOperationException("HEX and palette action lost their connected glass shape.");
        MoveActionPointer(SettingsCenter(_dialogsView.ShareDialog.WidgetColorPicker)); await Task.Delay(260, _runtime.Lifetime.Token);
        if (_dialogsView.ShareDialog.WidgetColorPicker.Background.A <= 32) throw new InvalidOperationException("Palette action has no glass hover feedback.");
        RouteWaveformClick(SettingsCenter(_dialogsView.ShareDialog.WidgetColorPicker));
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetColorPopup?.Reveal == 1 && !_dialogsView.ShareDialog.WidgetPreview.NativeVisible);
        var popup = _dialogsView.ShareDialog.WidgetColorPopup!;
        if (popup.FindVisualRoot() != Window || !_dialogsView.ShareDialog.WidgetPreview.HasSnapshot || !_dialogsView.ShareDialog.WidgetPreview.PopupFrozen ||
            _dialogsView.ShareDialog.WidgetPreview.Bounds != bounds || widgetBrowsers[^1].Navigations != loads || _dialogsView.ShareDialog.WidgetPreview.Loading ||
            KeyboardFocusFeedback.IsVisible(popup.Spectrum) || popup.SelectedColor != colors[1])
            throw new InvalidOperationException("Opening the in-app color menu reloaded/resized the widget or lost its painted frame.");
        RouteWaveformClick(popup.Spectrum.SpectrumBounds.Center);
        CaptureUiPreview("share-widget-color-picker");
        if (_dialogsView.ShareDialog.EmbedColor.Text != ShareDialog.WidgetHex(popup.SelectedColor) || popup.SelectedColor == colors[1])
            throw new InvalidOperationException("Color spectrum did not update the actual widget color.");
        if (!_dialogsView.ShareDialog.WidgetPreview.HasSnapshot || _dialogsView.ShareDialog.WidgetPreview.Loading)
            throw new InvalidOperationException("Editing a color blanked the widget under its popup.");
        RouteShareKey(Key.Escape);
        if (popup.IsOpen || !_dialogsView.ShareDialog.Dialog.IsOpen || !_dialogsView.ShareDialog.WidgetPreview.PopupFrozen) throw new InvalidOperationException("Escape closed Share or released the frame before the popup finished closing.");
        await WaitForLikedLayoutAsync(() => !popup.IsVisible);
        _dialogsView.ShareDialog.EmbedColor.Text = before;
        await WaitForLikedLayoutAsync(() => _dialogsView.ShareDialog.WidgetPreview.NativeVisible);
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
        var bounds = _dialogsView.ShareDialog.WidgetPreview.Bounds;
        var point = new Point(bounds.X + bounds.Width * .12, bounds.Y + bounds.Height * .8);
        var expected = ReadNativeChatVideoPixel(display, point);
        string? failure = null; var samples = 0;
        void Sample()
        {
            if (!_dialogsView.ShareDialog.Dialog.IsOpen || _dialogsView.ShareDialog.Dialog.Running) return;
            var actual = ReadNativeChatVideoPixel(display, point); samples++;
            for (var shift = 0; shift <= 16; shift += 8)
                if (Math.Abs((double)((actual >> shift) & 255) - (double)((expected >> shift) & 255)) > 4)
                    failure ??= $"Widget flashed during {name}: actual=#{actual:x6}, expected=#{expected:x6}, visible={_dialogsView.ShareDialog.WidgetPreview.NativeVisible}, frozen={_dialogsView.ShareDialog.WidgetPreview.PopupFrozen}, refreshing={_dialogsView.ShareDialog.WidgetPreview.Refreshing}.";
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
        var image = ImageResult.FromMemory(_dialogsView.ShareDialog.WidgetPreview.SnapshotPng.ToArray(), ColorComponents.RedGreenBlueAlpha);
        var offset = ((int)(image.Height * .002) * image.Width + (int)(image.Width * .002)) * 4;
        if (Math.Abs(image.Data[offset] - 24) > 3 || Math.Abs(image.Data[offset + 1] - 24) > 3 || Math.Abs(image.Data[offset + 2] - 28) > 3)
            throw new InvalidOperationException("Native browser paints a square player corner instead of the shared rounded viewport.");
        var width = (int)Math.Ceiling(_dialogsView.ShareDialog.WidgetPreview.ActualWidth * Window.DpiScale);
        var height = (int)Math.Ceiling(_dialogsView.ShareDialog.WidgetPreview.ActualHeight * Window.DpiScale);
        using var scope = Window.GraphicsFactory.AcquireBackgroundRenderScope();
        using var surface = Window.GraphicsFactory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(width, height, Window.DpiScale));
        using var context = Window.GraphicsFactory.CreateContext(surface);
        context.BeginFrame(surface); context.Clear(Color.Transparent); context.Translate(-_dialogsView.ShareDialog.WidgetPreview.Bounds.X, -_dialogsView.ShareDialog.WidgetPreview.Bounds.Y);
        _dialogsView.ShareDialog.WidgetPreview.Render(context); context.EndFrame();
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
