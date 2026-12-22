using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Browser;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ShareDialog
{
    internal TextBlock EmbedCode = null!;
    internal TextBox EmbedColor = null!;
    internal CopyFeedbackGlyph EmbedCopyGlyph = null!;
    internal EmbeddedWidgetPreview WidgetPreview = null!;
    internal Button EmbedCopy = null!, EmbedCompact = null!, EmbedVisualButton = null!;
    internal SegmentedSelector EmbedLayout = null!;
    internal Grid EmbedColorRow = null!;
    internal Button WidgetColorPicker = null!;
    internal WidgetHexField WidgetHexField = null!;
    internal WidgetColorPopup? WidgetColorPopup;
    private bool openingShareWidgetColor;
    internal readonly List<(Button Button, WidgetColorSwatch Swatch)> WidgetSwatches = [];
    internal Color[] WidgetColors = ArtworkSwatches.Fallback.ToArray();
    private bool settingShareWidgetColor;
    private bool EmbedVisual;

    private FrameworkElement ShareEmbedView()
    {
        EmbedLayout = new SegmentedSelector("list-bullets", UiText.Get("library.layout.compact"), "image", UiText.Get("playlist.widget.withArtwork"), SetEmbedLayout, liquidGlass: true);
        EmbedCompact = EmbedLayout.First; EmbedVisualButton = EmbedLayout.Second;
        EmbedColor = new TextBox().Text("#FF5500").MaxLength(7).FontSize(13).Height(40).Padding(10, 0)
            .CornerRadius(0).BorderThickness(0).Background(Color.Transparent);
        EmbedColor.OnTextChanged(_ => RefreshShareEmbed());
        WidgetHexField = new WidgetHexField(EmbedColor);
        WidgetColorPicker = TrackButtons.Icon(Icons.View("palette", 20, Color.White), () => context.Run(ToggleWidgetColorAsync), TrackButtons.Glass, 40).Hint(UiText.Get("playlist.edit.chooseColor"));
        ((MaterialTrackButton)WidgetColorPicker).UseLightGlassFinish();
        ((MaterialTrackButton)WidgetColorPicker).Connect(false);
        var swatches = new Grid().Columns("*,*,*,*,*").Rows("40");
        for (var index = 0; index < 5; index++)
        {
            var slot = index;
            var swatch = new WidgetColorSwatch();
            var button = TrackButtons.Icon(swatch, () => EmbedColor.Text = WidgetHex(WidgetColors[slot]), TrackButtons.Text, 40).CenterHorizontal();
            WidgetSwatches.Add((button, swatch)); swatches.Add(button.Column(index));
        }
        EmbedColorRow = new Grid().Columns("Auto,*,130").Rows("40").Spacing(10).Children(
            new TextBlock().Text(UiText.Get("playlist.widget.color")).FontSize(13).Foreground(Color.White).CenterVertical(), swatches.Column(1),
            new Grid().Columns("*,40").Spacing(2).Children(WidgetHexField, WidgetColorPicker.Column(1)).Column(2));
        EmbedCode = new TextBlock().TextTrimming(TextTrimming.CharacterEllipsis).Height(26).FontSize(12).VerticalTextAlignment(TextAlignment.Center).IsHitTestVisible(false);
        EmbedCopyGlyph = new CopyFeedbackGlyph { Reverted = () => EmbedCopy.Hint(UiText.Get("clipboard.copyCode")) };
        EmbedCopy = TrackButtons.Icon(EmbedCopyGlyph, CopyEmbed, TrackButtons.Glass, 48).Hint(UiText.Get("clipboard.copyCode"));
        ((MaterialTrackButton)EmbedCopy).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)EmbedCopy).UseGlassAccentStateLayer();
        WidgetPreview = new EmbeddedWidgetPreview(() => Dialog?.IsOpen == true && (!Closing || PreparingClose) && Tab.Value == 2 &&
            !Dialog.Running && !Content.Animating && !Content.Resizing && !Pages.Animating && WidgetColorPopup?.IsVisible != true)
            { ViewportChanged = FitShareContent };
        return new StackPanel().Vertical().Spacing(14).Children(
            EmbedLayout, EmbedColorRow,
            new Border().CornerRadius(12).BorderThickness(0).ClipToBounds().Child(WidgetPreview),
            new Grid().Columns("*,48").Rows("48").Spacing(12).Children(
                new GlassCard { HoverEnabled = false, ShadowEnabled = false }.CornerRadius(24)
                    .Background(GlassSheen.LightControlTint(TrackButtons.GlassSurface)).Padding(16, 0).Child(EmbedCode.CenterVertical()),
                EmbedCopy.Column(1)));
    }

    private void ResetShareEmbed()
    { EmbedVisual = false; EmbedLayout.Select(false, animate: false); SetWidgetSwatches(ArtworkSwatches.Fallback); EmbedColor.Text = "#FF5500"; RefreshShareEmbed(); }

    internal void SetEmbedLayout(bool visual)
    { EmbedVisual = visual; RefreshShareEmbed(); }

    internal async Task ToggleWidgetColorAsync()
    {
        if (WidgetColorPopup?.IsOpen == true) { WidgetColorPopup.Close(); return; }
        if (openingShareWidgetColor || !Dialog.IsOpen || Closing) return;
        openingShareWidgetColor = true; var generation = Generation;
        try
        {
            await WidgetPreview.FreezeForPopupAsync();
            if (context.Disposed() || generation != Generation || !Dialog.IsOpen || Closing || Tab.Value != 2) return;
            WidgetColorPopup ??= new WidgetColorPopup(() => WidgetColorPicker.Bounds)
            {
                ColorChanged = color => { if (!settingShareWidgetColor) EmbedColor.Text = WidgetHex(color); },
                Hidden = () => { WidgetPreview.ResumeFromPopup(); }
            };
            if (TryWidgetColor(EmbedColor.Text, out var color)) WidgetColorPopup.SetColor(color);
            WidgetColorPopup.Show(WidgetColorPicker);
        }
        finally
        {
            openingShareWidgetColor = false;
            if (WidgetColorPopup?.IsVisible != true) WidgetPreview.ResumeFromPopup();
        }
    }

    private void RefreshShareEmbed()
    {
        if (EmbedCode == null || EmbedCopy == null) return;
        EmbedLayout.Select(EmbedVisual);
        RefreshShareWidgetColors();
        var embedUri = LinkUri == null ? null : Target?.Playlist is { } playlist ? PlaylistSharing.EmbedUri(playlist) : LinkUri;
        EmbedCode.Text = embedUri == null ? "" : ShareContent.BuildShareEmbed(embedUri, EmbedVisual, Target?.Playlist != null, EmbedColor.Text);
        EmbedCopy.IsEnabled = EmbedCode.Text.Length > 0;
        EmbedCopyGlyph.Reset(); EmbedCopy.Hint(UiText.Get("clipboard.copyCode"));
        if (EmbedCode.Text.Length > 0)
        {
            var iframe = System.Xml.Linq.XElement.Parse(EmbedCode.Text);
            WidgetPreview.Configure(iframe.Attribute("src")!.Value, (EmbedVisual || Target?.Playlist != null) ? 450 : 166);
        }
        else WidgetPreview.Configure(null, EmbedVisual ? 450 : 166);
        if (Tab.Value == 2 && Dialog?.IsOpen == true) WidgetPreview.Activate();
        if (Tab.Value == 2) SetShareMessage(LinkUri == null ? UiText.Get("share.embed.missingLink") :
            EmbedCopy.IsEnabled ? "" : UiText.Get("playlist.edit.colorInvalid"));
    }

    internal void CopyEmbed()
    {
        if (!EmbedCopy.IsEnabled) return;
        var clipboard = Clipboard ?? Application.Current.PlatformServices.Clipboard;
        var copied = clipboard?.TrySetText(EmbedCode.Text) == true;
        if (copied) EmbedCopyGlyph.ShowCopied(); else EmbedCopyGlyph.Reset();
        EmbedCopy.Hint(copied ? UiText.Get("clipboard.copied") : UiText.Get("clipboard.copyRetry"));
    }

    private void FitShareWidgetPreview()
    {
        // Reserve tabs, options, code row, gaps and the track plaque. Keep the
        // full player at 450px on roomy screens; scale its page on small ones.
        var logical = EmbedVisual || Target?.Playlist != null ? 450 : 166;
        WidgetPreview.Height = Math.Min(logical, Math.Max(96, context.Window().ClientSize.Height - 414));
    }

    internal static string WidgetHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    internal static bool TryWidgetColor(string value, out Color color)
    {
        color = default;
        if (value.Length != 7 || value[0] != '#' || !uint.TryParse(value.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out var rgb)) return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); return true;
    }

    internal void SetWidgetSwatches(Color[] colors)
    { WidgetColors = colors.ToArray(); RefreshShareWidgetColors(); }
    private void RefreshShareWidgetColors()
    {
        if (WidgetColorPicker == null) return;
        var valid = TryWidgetColor(EmbedColor.Text, out var selected);
        if (valid)
        {
            settingShareWidgetColor = true;
            try { WidgetColorPopup?.SetColor(selected); }
            finally { settingShareWidgetColor = false; }
        }
        for (var index = 0; index < WidgetSwatches.Count; index++)
        {
            WidgetSwatches[index].Swatch.Set(WidgetColors[index], valid && selected == WidgetColors[index]);
            WidgetSwatches[index].Button.Hint(WidgetHex(WidgetColors[index]));
        }
    }
}
