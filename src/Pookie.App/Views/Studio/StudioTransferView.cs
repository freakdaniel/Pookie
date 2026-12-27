using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.Localization;

namespace Pookie.App;

// Keep the editor's cover and track positions while replacing editing controls
// with read-only progress. A completed PUT is distinct from a confirmed track.
internal sealed class StudioTransferView
{
    internal Grid Header { get; }
    internal StackPanel Body { get; } = new StackPanel().Vertical().Spacing(16).IsVisible(false);
    internal Button Cancel { get; }
    private readonly TextBlock heading = new TextBlock().FontSize(22).SemiBold().CenterVertical();
    private readonly TextBlock access = Caption();
    private readonly TransformDecorator accessGroup = new();
    private readonly AnimationClock cancelExit = new(TimeSpan.FromMilliseconds(300), Easing.Linear);
    // The SVG tint contains only RGB. Match the caption's alpha on the image itself.
    private readonly Image accessIcon = new Image().Width(16).Height(16).CenterVertical().Opacity(ShellAppearance.Muted.A / 255d);
    private readonly Grid placeholder = new Grid().Children(new CoverBackground(), Icons.View("music-notes", 60, Color.White).Center());
    private readonly Image cover = new Image().StretchMode(Stretch.UniformToFill);
    private readonly TextBlock title = new TextBlock().FontSize(23).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
    private readonly TextBlock subtitle = Caption().FontSize(15);
    private readonly TextBlock stage = Caption();
    private readonly TextBlock percent = new TextBlock().FontSize(16).SemiBold().Foreground(Color.White);
    private readonly LoadingSpinner spinner = new LoadingSpinner().Width(16).Height(16).Foreground(Color.White).CenterVertical();
    private readonly TransferBar bar = new TransferBar().Height(7);
    private readonly StackPanel list = new StackPanel().Vertical().Spacing(5);
    private readonly List<TransferRow> rows = [];
    private readonly AnimationClock reveal = new(TimeSpan.FromMilliseconds(220), Easing.CubicBezier(.2, 0, 0, 1));
    private long totalBytes;
    private StudioUploadProgress last;

    private static TextBlock Caption() => new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted)
        .TextTrimming(TextTrimming.CharacterEllipsis).CenterVertical();

    internal StudioTransferView(Action cancel)
    {
        Cancel = StudioDraft.RedGlass(TrackButtons.Action(new StackPanel().Horizontal().Spacing(7).Children(
            Icons.View("x-mark", 16, Color.White).CenterVertical(),
            new TextBlock().Text(UiText.Get("common.cancel")).Foreground(Color.White).FontSize(13).SemiBold().CenterVertical()),
            cancel, TrackButtons.Glass, 36)).Margin(18, 0, 0, 0);
        accessGroup.Child = new StackPanel().Horizontal().Spacing(6).CenterVertical().Children(accessIcon, access);
        Header = new Grid().Columns("*,Auto,Auto").Height(36).Margin(0, 0, 0, 16).IsVisible(false).Children(
            heading, accessGroup.Column(1), Cancel.Column(2));
        cancelExit.TickCallback = t =>
        {
            Cancel.Opacity = 1 - HeaderSearchField.SearchPhase(t, 0, .56);
            var shift = (Cancel.ActualWidth + Cancel.Margin.Left) * HeaderSearchField.SearchPhase(t, .36, 1);
            accessGroup.Transform = Matrix3x2.CreateTranslation((float)shift, 0);
        };
        cancelExit.CompletedCallback = HideCancel;
        var art = new Border().Width(150).Height(150).BorderThickness(0).CornerRadius(18).ClipToBounds()
            .Child(new Grid().Children(placeholder, cover));
        var details = new StackPanel().Vertical().Spacing(5).Children(title, subtitle);
        var transfer = new StackPanel().Vertical().Spacing(10).Children(
            new Grid().Columns("16,*,Auto").Spacing(8).Children(spinner, stage.Column(1), percent.Column(2)), bar);
        var summary = new StackPanel().Vertical().Spacing(22).CenterVertical().Column(1).Children(details, transfer);
        Body.Children(new Grid().Columns("Auto,*").Spacing(20).Children(art, summary), list);
        reveal.TickCallback = t => Header.Opacity = Body.Opacity = t;
    }

    internal void Show(StudioRelease release, ImageSource? source, string caption)
    {
        heading.Text = caption;
        access.Text = UiText.Get(release.IsPrivate ? "privacy.private" : "privacy.public");
        accessIcon.Source = Icons.Source(release.IsPrivate ? "lock-simple" : "globe", ShellAppearance.Muted);
        placeholder.IsVisible = source == null;
        cover.Source = source;
        var animate = !DesktopMotion.PrefersReducedMotion();
        bar.Animate = animate;
        title.Text = !release.Multiple ? release.Tracks[0].Title : release.HasRelease ? release.Title : UiText.Get("common.tracks");
        var artist = release.Get(StudioField.Artist, release.Multiple ? null : release.Tracks[0]);
        var type = release.HasRelease ? release.Type == StudioReleaseType.Ep ? "EP" : UiText.Get("common.album") : "";
        var time = release.Duration is { } duration ? TrackText.FormatTime(duration.TotalSeconds) : "";
        subtitle.Text = string.Join("  ·  ", new[] { artist, type, time }.Where(x => !string.IsNullOrWhiteSpace(x)));
        totalBytes = release.Bytes;
        last = default;
        list.IsVisible = release.Multiple;
        if (release.Multiple)
        {
            list.Add(new TextBlock().Text(UiText.Get("common.tracks")).FontSize(18).SemiBold().Height(36).Margin(0, 0, 0, 11)
                .VerticalTextAlignment(TextAlignment.Center));
            long offset = 0;
            foreach (var track in release.Tracks)
            {
                var row = new TransferRow(track, release.Get(StudioField.Artist, track), offset, animate);
                rows.Add(row);
                list.Add(row.View);
                offset += track.File.Bytes;
            }
        }
        stage.Text = UiText.Get("common.preparing");
        percent.Text = "";
        TrackButtons.SetAvailability(Cancel, available: true, pending: false);
        Header.IsVisible = Body.IsVisible = Cancel.IsVisible = true;
        spinner.IsActive = true;
        Header.Opacity = Body.Opacity = animate ? 0 : 1;
        if (animate) reveal.Start();
    }

    internal void Report(StudioUploadProgress value)
    {
        if (value == last) return;
        var index = value.Index - 1;
        if (last.Index != value.Index || last.Saving != value.Saving || last.SavingRelease != value.SavingRelease)
        {
            if (value.Saving && !last.Saving)
            {
                // Block clicks without applying the disabled tint before the fade.
                TrackButtons.SetAvailability(Cancel, available: false, pending: true);
                if (bar.Animate && Cancel.ActualWidth > 0) cancelExit.Start();
                else HideCancel();
            }
            stage.Text = value.SavingRelease ? UiText.Get("studio.savingRelease")
                : value.Saving && value.Count == 1 ? UiText.Get("studio.savingTrack")
                : value.Saving ? UiText.Format("studio.saving", value.Index, value.Count)
                : value.Count == 1 ? UiText.Get("common.loading") : UiText.Format("studio.uploadProgress", value.Index, value.Count);
            for (var i = 0; i < rows.Count; ++i)
            {
                var state = value.Saving && !value.SavingRelease && i == index ? Phase.Saving
                    : value.Saving || i < index ? Phase.Transferred
                    : i == index ? Phase.Active : Phase.Waiting;
                rows[i].Update(state);
            }
        }
        if (!value.Saving && rows.Count > 0) rows[index].Percent(value.Percent);
        var fraction = value.Saving ? 1 : rows.Count == 0 ? value.Percent / 100d
            : (rows[index].Offset + rows[index].Bytes * value.Percent / 100d) / totalBytes;
        percent.Text = value.Saving ? "" : $"{(int)Math.Floor(fraction * 100 + 1e-8)}%";
        bar.MoveTo(fraction);
        last = value;
    }

    private void HideCancel()
    {
        Cancel.IsVisible = false;
        accessGroup.Transform = Matrix3x2.Identity;
    }

    internal void Hide()
    {
        reveal.Stop();
        cancelExit.Stop();
        HideCancel();
        spinner.IsActive = Header.IsVisible = Body.IsVisible = false;
        bar.Reset();
        cover.Source = null;
        rows.Clear();
        foreach (var child in list.Children.ToArray()) { list.Remove(child); (child as IDisposable)?.Dispose(); }
    }

    private enum Phase
    {
        /// <summary>Queued for transfer</summary>
        Waiting,
        /// <summary>Uploading audio</summary>
        Active,
        /// <summary>Audio transfer complete</summary>
        Transferred,
        /// <summary>Saving release metadata</summary>
        Saving
    }

    private sealed class TransferRow
    {
        internal Border View { get; }
        internal long Offset { get; }
        internal long Bytes { get; }
        private readonly Image clock = Icons.View("clock", 18, ShellAppearance.Muted).Center();
        private readonly StudioProgressRing ring = new StudioProgressRing().Width(20).Height(20).Center().Opacity(0);
        private readonly Image check = Icons.View("check", 20, TrackButtons.OnConfirmed).Center().Opacity(0);
        private readonly Border disk = new Border().Width(38).Height(38).BorderThickness(0).CornerRadius(19)
            .Background(TrackButtons.TonalSurface);
        private readonly TextBlock status = Caption().SemiBold();
        private Phase? phase;

        internal TransferRow(StudioTrack track, string artist, long offset, bool animate)
        {
            Offset = offset;
            Bytes = track.File.Bytes;
            var details = new StackPanel().Vertical().Spacing(4).CenterVertical().Children(
                new TextBlock().Text(track.Title).FontSize(14).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis), Caption().Text(artist));
            var duration = track.File.Duration is { } time ? TrackText.FormatTime(time.TotalSeconds) : "—";
            var icon = disk.Child(new Grid().Children(clock, ring, check)).CenterVertical();
            View = new Border().CornerRadius(14).BorderThickness(0).Padding(12, 6, 18, 6).Background(Color.FromRgb(32, 32, 36))
                .Child(new Grid().Columns("Auto,*,Auto,Auto").Spacing(12).MinHeight(49).Children(
                    icon, details.Column(1), Caption().Text(duration).Column(2), status.Column(3).MinWidth(110).TextAlignment(TextAlignment.Right)));
            Update(Phase.Waiting);
            if (!animate) return;
            var ease = Easing.CubicBezier(.2, 0, 0, 1);
            disk.Transitions = [Transition.Create(Control.BackgroundProperty, 220, ease)];
            clock.Transitions = check.Transitions = [Transition.Create(UIElement.OpacityProperty, 220, ease)];
            ring.Transitions = [Transition.Create(UIElement.OpacityProperty, 220, ease),
                Transition.Create(StudioProgressRing.FractionProperty, 140, ease)];
        }

        internal void Percent(int value)
        {
            ring.Update(value / 100d);
            status.Text = $"{value}%";
        }

        internal void Update(Phase next)
        {
            if (phase == next) return;
            phase = next;
            // The file stays uploaded while SoundCloud saves its metadata.
            var uploaded = next is Phase.Transferred or Phase.Saving;
            clock.Opacity = next == Phase.Waiting ? 1 : 0;
            ring.Opacity = next == Phase.Active ? 1 : 0;
            check.Opacity = uploaded ? 1 : 0;
            disk.Background = uploaded ? TrackButtons.ConfirmedSurface : TrackButtons.TonalSurface;
            status.Foreground = next == Phase.Waiting ? ShellAppearance.Muted : Color.White;
            status.Text = next switch
            {
                Phase.Waiting => UiText.Get("studio.queued"),
                Phase.Transferred => UiText.Get("studio.transferred"),
                Phase.Saving => UiText.Get("studio.savingTrack"),
                _ => ""
            };
        }
    }

    private sealed class TransferBar : Control
    {
        private readonly AnimationClock motion = new(TimeSpan.FromMilliseconds(180), Easing.CubicBezier(.2, 0, 0, 1));
        private double fraction, target;
        internal bool Animate { get; set; }
        internal void Reset() { motion.Stop(); fraction = target = 0; InvalidateVisual(); }
        internal void MoveTo(double value)
        {
            if (target == value) return;
            motion.Stop();
            target = value;
            var from = fraction;
            if (!Animate) { fraction = value; InvalidateVisual(); return; }
            motion.TickCallback = t => { fraction = from + (target - from) * t; InvalidateVisual(); };
            motion.Start();
        }
        /// <inheritdoc/>
        protected override void OnRender(IGraphicsContext context)
        {
            var r = Bounds;
            context.FillRoundedRectangle(r, 3.5, 3.5, TrackButtons.TonalSurface);
            if (fraction <= 0) return;
            var fill = new Rect(r.X, r.Y, Math.Min(r.Width, Math.Max(7, r.Width * fraction)), r.Height);
            context.FillRoundedRectangle(fill, 3.5, 3.5, Color.White);
        }
        /// <inheritdoc/>
        protected override void OnDispose() { motion.Stop(); base.OnDispose(); }
    }

    private sealed class CoverBackground : Control
    {
        /// <inheritdoc/>
        protected override void OnRender(IGraphicsContext context) =>
            context.FillRoundedRectangle(Bounds, 18, 18, new LinearGradientBrush(new Point(Bounds.X, Bounds.Y), new Point(Bounds.Right, Bounds.Bottom),
                [new(0, Color.FromRgb(99, 164, 255)), new(.56, Color.FromRgb(55, 96, 188)), new(1, Color.FromRgb(57, 48, 122))]));
    }
}
