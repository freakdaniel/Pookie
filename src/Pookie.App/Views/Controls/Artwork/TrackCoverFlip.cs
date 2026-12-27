using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Pookie.Localization;

namespace Pookie.App;

// Keep the button and its hit area stationary. The original artwork layer
// handles loading and placeholders whenever the front is at rest.
internal sealed class TrackCoverFlip : Control
{
    private const int TurnMs = 280;
    private readonly Button button;
    private readonly FrameworkElement front;
    private readonly Image cover;
    private readonly AnimationClock turn = new(TimeSpan.FromMilliseconds(TurnMs), Easing.CubicBezier(.77, 0, .175, 1));
    private readonly PathGeometry face = new();
    private WriteableBitmap? pixels;
    private IImage? video, artwork;
    private double from, target;
    internal double Progress { get; private set; }

    internal TrackCoverFlip(Button button, FrameworkElement front, Image cover)
    {
        this.button = button;
        this.front = front;
        this.cover = cover;
        IsHitTestVisible = false;
        turn.TickCallback = value => SetProgress(from + (target - from) * value);
        turn.CompletedCallback = () => SetProgress(target);
    }

    internal void UpdateFrame(WriteableBitmap frame)
    {
        if (pixels != frame)
        {
            var first = pixels == null;
            video?.Dispose();
            // The backdrop owns the streaming pixels. Only borrow a view here.
            video = BitmapImage.Create(Application.Current.GraphicsFactory, frame);
            pixels = frame;
            if (first)
            {
                button.Hint(UiText.Get("artwork.flip"));
                FlipTo(1);
            }
        }
        if (Progress >= .5) InvalidateVisual();
    }

    internal bool TryFlip()
    {
        if (pixels == null) return false;
        FlipTo(1 - target, KeyboardFocusFeedback.IsVisible(button));
        return true;
    }

    private void FlipTo(double side, bool immediate = false)
    {
        turn.Stop();
        from = Progress;
        target = side;
        if (immediate || from == target) { SetProgress(target); return; }
        turn.Duration = TimeSpan.FromMilliseconds(TurnMs * Math.Sqrt(Math.Abs(target - from)));
        turn.Start();
    }

    private void SetProgress(double value)
    {
        Progress = value;
        front.Opacity = value == 0 ? 1 : 0;
        if (value is 0 or 1) { artwork?.Dispose(); artwork = null; }
        InvalidateVisual();
    }

    internal void Reset()
    {
        FlipTo(0, immediate: true);
        button.Hint(UiText.Get("artwork.view"));
        video?.Dispose();
        video = null;
        pixels = null;
    }

    /// <inheritdoc/>
    protected override void OnDispose()
    {
        turn.Stop();
        artwork?.Dispose();
        video?.Dispose();
        base.OnDispose();
    }

    /// <inheritdoc/>
    protected override void OnRender(IGraphicsContext context)
    {
        if (Progress == 0 || Bounds.IsEmpty) return;
        var back = Progress >= .5;
        var image = back ? video : artwork ??= (cover.Source as ImageSource)?.CreateImage(Application.Current.GraphicsFactory);
        context.Save();
        try
        {
            if (Progress == 1 && image != null)
            {
                context.SetClipRoundedRect(Bounds, 10, 10);
                context.DrawImage(image, Bounds, Crop(image));
            }
            else DrawTurn(context, image, (back ? Progress - 1 : Progress) * Math.PI);
        }
        finally { context.Restore(); }
    }

    private Rect Crop(IImage image)
    {
        var scale = Math.Max(Bounds.Width / image.PixelWidth, Bounds.Height / image.PixelHeight);
        var w = Bounds.Width / scale;
        var h = Bounds.Height / scale;
        return new((image.PixelWidth - w) / 2, (image.PixelHeight - h) / 2, w, h);
    }

    private void DrawTurn(IGraphicsContext context, IImage? image, double angle)
    {
        // Project a vertical hinge, switching textures edge-on so neither face
        // is mirrored. Fit the nearer edge inside the original square.
        var tilt = Math.Sin(angle);
        var depth = .14 * tilt;
        var width = Bounds.Width * Math.Cos(angle);
        var center = Bounds.Center;
        double Scale(double u) => (1 - Math.Abs(depth)) / (1 + depth * u);
        double X(double u) => center.X + width * .5 * u * Scale(u);
        double HalfHeight(double u) => Bounds.Height * .5 * Scale(u);
        var left = X(-1); var right = X(1);
        var l = HalfHeight(-1); var r = HalfHeight(1);
        if (right - left < 1)
        {
            context.FillRectangle(new Rect(center.X - .5, center.Y - l, 1, l * 2), Color.White);
            return;
        }
        var radius = Math.Min(10, (right - left) / 2);
        face.Reset();
        face.MoveTo(left, center.Y - l + radius);
        face.QuadTo(left, center.Y - l, left + radius, center.Y - l);
        face.LineTo(right - radius, center.Y - r);
        face.QuadTo(right, center.Y - r, right, center.Y - r + radius);
        face.LineTo(right, center.Y + r - radius);
        face.QuadTo(right, center.Y + r, right - radius, center.Y + r);
        face.LineTo(left + radius, center.Y + l);
        face.QuadTo(left, center.Y + l, left, center.Y + l - radius);
        face.Close();
        context.SetClipPath(face);
        if (image != null)
        {
            // Share physical pixel boundaries between adjacent texture strips.
            var crop = Crop(image);
            var offset = context.GetTransform().M31;
            var dpi = context.DpiScale;
            double Snap(double x) => Math.Round((x + offset) * dpi) / dpi - offset;
            const int strips = 48;
            var x = Snap(left);
            for (var i = 0; i < strips; i++)
            {
                var u = 2d * (i + 1) / strips - 1;
                var next = Snap(X(u));
                if (next <= x) continue;
                var h = Math.Max(HalfHeight(u - 2d / strips), HalfHeight(u));
                context.DrawImage(image, new Rect(x, center.Y - h, next - x, 2 * h),
                    new Rect(crop.X + crop.Width * i / strips, crop.Y, crop.Width / strips, crop.Height));
                x = next;
            }
        }
        else if (cover.Source is IVectorImageSource placeholder)
            placeholder.Render(context, new Rect(left, Bounds.Y, right - left, Bounds.Height));
        context.FillRectangle(Bounds, Color.FromArgb((byte)(Math.Abs(tilt) * 78), 0, 0, 0));
    }
}
