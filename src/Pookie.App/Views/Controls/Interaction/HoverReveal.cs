using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

// Keep hover details visible across brief pointer excursions and throughout a drag.
internal sealed class HoverReveal : IDisposable
{
    private readonly FrameworkElement owner;
    private readonly Func<bool> hold;
    private readonly Action<bool> reveal;
    private readonly DispatcherTimer timer = new(TimeSpan.FromMilliseconds(280));

    /// <summary>Tracks pointer presence and requests visibility changes</summary>
    /// <param name="owner">Element whose pointer state is observed</param>
    /// <param name="reveal">Applies the requested visibility</param>
    /// <param name="hold">Optional predicate that keeps the content visible</param>
    public HoverReveal(FrameworkElement owner, Action<bool> reveal, Func<bool>? hold = null)
    {
        this.owner = owner; this.reveal = reveal; this.hold = hold ?? (() => owner.IsMouseCaptured);
        owner.MouseEnter += OnPointerShow;
        owner.MouseLeave += OnPointerHideLater;
        owner.MouseDown += OnMouseDown;
        owner.MouseUp += OnMouseUp;
        timer.Tick += Hide;
    }

    private void OnPointerShow(MouseEventArgs e) => Show();
    private void Show() { timer.Stop(); reveal(true); }
    private void OnPointerHideLater(MouseEventArgs e) => HideLater();
    private void HideLater() { timer.Stop(); timer.Start(); }
    private void OnMouseDown(MouseEventArgs args) { if (args.Button == MouseButton.Left) Show(); }
    private void OnMouseUp(MouseEventArgs args) { if (!owner.IsMouseOver) HideLater(); }
    private void Hide()
    {
        if (hold()) return;
        timer.Stop();
        if (!owner.IsMouseOver) reveal(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        timer.Dispose();
        owner.MouseEnter -= OnPointerShow; owner.MouseLeave -= OnPointerHideLater;
        owner.MouseDown -= OnMouseDown; owner.MouseUp -= OnMouseUp;
    }
}
