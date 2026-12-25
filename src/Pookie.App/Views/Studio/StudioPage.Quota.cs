using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class StudioPage
{
    internal Button QuotaButton { get; private set; } = null!;
    internal InAppPopup QuotaPopup { get; } = new();
    private readonly QuotaRing quotaRing = new();
    private readonly TextBlock remaining = new TextBlock().FontSize(22).Bold();
    private readonly LoadingSpinner uploading = new LoadingSpinner().Foreground(Color.White).Width(18).Height(18);
    private Image uploadIcon = null!;

    private StackPanel UploadActions()
    {
        uploadIcon = Icons.View("upload-simple", 18, Color.White);
        draftLabel = new TextBlock().Text(UiText.Get("studio.uploadTrack")).FontSize(13).SemiBold().Foreground(Color.White).CenterVertical();
        DraftButton = TrackButtons.Action(new StackPanel().Horizontal().Spacing(7).Children(
            new Grid().CenterVertical().Children(uploadIcon, uploading), draftLabel),
            () => runtime.Run(ToggleDraftAsync), TrackButtons.Glass, 36).Padding(12, 0, 15, 0);
        DraftButton.IsEnabled = false;

        var info = new Border().Background(Color.Transparent).Padding(7)
            .Child(Icons.View("info", 20, TextAppearance.MutedIcon)).Hint(UiText.Get("studio.quotaHint"));
        var card = new GlassCard { HoverEnabled = false }.Background(PopupAppearance.Surface)
            .CornerRadius(18).Padding(16, 12, 10, 12).Child(
                new Grid().Columns("Auto,Auto").Spacing(18).Children(
                    new StackPanel().Vertical().Spacing(4).Children(
                        new TextBlock().Text(UiText.Get("studio.remaining")).FontSize(13).Foreground(ShellAppearance.Muted),
                        remaining), info.Column(1).CenterVertical()));

        QuotaButton = TrackButtons.Icon(quotaRing.Width(20).Height(20), () =>
        {
            if (QuotaPopup.IsOpen) QuotaPopup.Close();
            else
            {
                QuotaPopup.ShowPopup(QuotaButton, card);
                runtime.Run(RefreshIfDueAsync);
            }
        }, TrackButtons.Glass, 36).Width(40).Hint(UiText.Get("studio.remaining"));
        QuotaPopup.InitializePopup(card, () => QuotaButton.TranslateRect(new Rect(Point.Zero, QuotaButton.Bounds.Size), runtime.Window),
            () => MenuPlacement.Below, alignCenter: true, keepTriggerClear: () => true);

        ((MaterialTrackButton)QuotaButton).UseLightGlassFinish();
        var upload = (MaterialTrackButton)DraftButton;
        upload.GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        upload.UseGlassAccentStateLayer();
        return TrackButtons.Connected(QuotaButton, DraftButton);
    }

    private void ShowQuota(UploadQuota? quota, UploadQuota? previous)
    {
        var limited = quota?.UnlimitedDuration != true;
        if (QuotaButton.IsVisible != limited)
        {
            var upload = (MaterialTrackButton)DraftButton;
            if (limited) upload.Connect(false);
            else
            {
                QuotaPopup.Close(immediate: true, restoreFocus: false);
                upload.Disconnect();
            }
            QuotaButton.IsVisible = limited;
        }
        if (!limited) return;

        if (previous?.UnlimitedDuration == true) previous = quota;
        SetValue(remaining, FormatQuota(previous), FormatQuota(quota));
        var fraction = quota?.UsedFraction;
        if (previousTracks != null && previous?.UsedFraction is double start && fraction is double end && start != end)
            Animate(quotaRing, t => quotaRing.Update(start + (end - start) * t));
        else quotaRing.Update(fraction);
    }

    private sealed class QuotaRing : Control
    {
        private readonly PathGeometry arc = new();
        private double? fraction;

        internal void Update(double? next)
        {
            if (fraction == next) return;
            fraction = next;
            InvalidateVisual();
        }

        protected override void OnRender(IGraphicsContext context)
        {
            const double radius = 7.5, thickness = 3;
            var center = Bounds.Center;
            var circle = new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2);
            context.DrawEllipse(circle, Color.FromArgb(78, 255, 255, 255), thickness);
            if (fraction == 1) context.DrawEllipse(circle, Color.White, thickness);
            else if (fraction is > 0)
            {
                const double start = -Math.PI / 2;
                arc.Reset();
                arc.Arc(center.X, center.Y, radius, radius, start, start + Math.Tau * fraction.Value, false);
                context.DrawPath(arc, Color.White, thickness);
            }
            else if (fraction == null)
                context.FillEllipse(new Rect(center.X - 1.5, center.Y - 1.5, 3, 3), Color.White);
        }
    }
}
