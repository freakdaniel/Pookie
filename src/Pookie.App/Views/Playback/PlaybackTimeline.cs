using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Audio;

namespace Pookie.App;

/// <summary>Compact playback rail with interpolated progress, buffer, loading animation and time labels.</summary>
internal sealed class PlaybackTimeline : IDisposable
{
    internal const int PollIntervalMs = 350;
    private readonly AnimationClock progressAnimation = new(TimeSpan.FromMilliseconds(PollIntervalMs), Easing.Linear);
    private readonly Func<bool> canAdvance;
    private readonly Func<double> movingScale;
    private readonly HoverReveal hover;
    private double progressFrom, progressTarget;

    internal Grid Root { get; }
    internal Slider Slider { get; }
    internal LoadingTrack Loading { get; } = new();
    internal BufferedTrack Buffer { get; } = new();
    internal TextBlock Position { get; }
    internal TextBlock Duration { get; }
    internal bool Updating { get; set; }
    internal bool Animating => progressAnimation.IsRunning;

    internal PlaybackTimeline(Slider slider, ObservableValue<string> currentTime, ObservableValue<string> totalTime,
        Func<bool> canAdvance, Func<double> movingScale)
    {
        this.canAdvance = canAdvance;
        this.movingScale = movingScale;
        Slider = slider;
        Loading.Height(12);
        Buffer.Height(12);
        progressAnimation.TickCallback = AdvancePlaybackProgress;
        Slider.Background = Color.Transparent;
        Slider.Padding = new Thickness(0);
        Position = new CommentTextBlock().BindText(currentTime).FontSize(11).Foreground(TextAppearance.Secondary)
            .Margin(0, 0, 4, 2).CenterVertical().Right().Column(0);
        Duration = new CommentTextBlock().BindText(totalTime).FontSize(11).Foreground(TextAppearance.Secondary)
            .Margin(4, 0, 0, 2).CenterVertical().Left().Column(2);
        foreach (var label in new[] { Position, Duration })
        {
            label.Opacity = 0;
            label.Transitions = [Transition.Create(UIElement.OpacityProperty, 200, Easing.CubicBezier(0.2, 0, 0, 1))];
        }
        // Fade the labels without removing their fixed columns from the layout.
        Root = new Grid().Columns("52,*,52").Rows("*").Spacing(0).Children(
            Position,
            new Grid().Columns("*").Rows("*").Height(12).CenterVertical().Column(1).Children(Buffer, Slider, Loading),
            Duration);
        hover = new HoverReveal(Root, visible =>
            { Position.Opacity = Duration.Opacity = visible ? 1 : 0; }, () => Slider.IsMouseCaptured);
    }

    internal void Stop() => progressAnimation.Stop();

    internal void ShowLoading(bool loading)
    {
        Loading.IsVisible = loading;
        Buffer.IsVisible = Slider.IsVisible = !loading;
        Loading.SetLoading(loading);
    }

    internal void SetDuration(double duration, bool reset = false)
    {
        var updating = Updating;
        Updating = true;
        try
        {
            if (reset) Slider.Value = 0;
            Slider.Maximum = Math.Max(1, duration);
        }
        finally { Updating = updating; }
    }

    internal void Update(AudioState state, double duration, bool paused)
    {
        progressAnimation.Stop();
        SetDuration(duration);
        progressFrom = Slider.Value;
        progressTarget = Math.Clamp(state.Position, 0, Slider.Maximum);
        if (!state.Playing || state.Buffering || paused)
            SetPlaybackProgress(progressTarget);
        else if (progressFrom != progressTarget)
            progressAnimation.Start();
    }

    private void AdvancePlaybackProgress(double fraction)
    {
        if (!canAdvance())
        {
            progressAnimation.Stop();
            return;
        }
        var position = progressFrom + (progressTarget - progressFrom) * fraction;
        if (OperatingSystem.IsLinux() && fraction < 1 && Slider.ActualWidth > 0 && movingScale() is > 0 and var scale)
        {
            // Subpixel slider changes widen the damaged area to include the
            // player even while the pointer is moving the page above it.
            var halfPixel = Slider.Maximum / (2 * Slider.ActualWidth * scale);
            if (Math.Abs(position - Slider.Value) < Math.Min(.1, halfPixel)) return;
        }
        SetPlaybackProgress(position);
    }

    private void SetPlaybackProgress(double position)
    {
        var updating = Updating;
        Updating = true;
        try { Slider.Value = position; }
        finally { Updating = updating; }
    }

    /// <summary>Stops frame callbacks and removes pointer tracking.</summary>
    public void Dispose()
    {
        Stop();
        hover.Dispose();
    }
}
