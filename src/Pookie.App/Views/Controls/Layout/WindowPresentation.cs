using System.Runtime.CompilerServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// Typed build-time extension of our pinned MewUI assembly; no runtime patching.
internal static class WindowPresentation
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_retainedFrameSurface")]
    internal static extern ref IRenderSurface? RetainedFrame(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_presentedFrameLost")]
    internal static extern ref bool PresentedFrameLost(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_preservingTarget")]
    private static extern ref object? PreservingTarget(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_renderFrameActive")]
    internal static extern ref bool IsRendering(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_renderContext")]
    private static extern ref IGraphicsContext? RenderContext(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ReleaseRetainedScene")]
    private static extern void ReleaseRetainedScene(Window owner);

    internal static void InvalidateFrame(Window window, bool recreate)
    {
        if (recreate)
        {
            // The retained context targets the old device even if the new surface has the same size.
            ReleaseRetainedScene(window);
            ref var context = ref RenderContext(window);
            context?.Dispose();
            context = null;
        }

        // Repaint the backing surface as well as copying the whole frame to the window.
        PreservingTarget(window) = null;
        PresentedFrameLost(window) = true;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ToggleDirtyRegionOverlay")]
    internal static extern void ToggleDirtyRegionOverlay(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_SubtreeContentVersion")]
    internal static extern int SubtreeContentVersion(UIElement element);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "PookieHoldWindowFrame")]
    internal static extern ref Func<bool>? HoldFrame(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "PookiePresentDirectly")]
    internal static extern ref Func<bool>? PresentDirectly(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "PookieWindowFramePresented")]
    internal static extern ref Action? FramePresented(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_drawingReferenceFrame")]
    internal static extern ref bool DrawDirectly(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "PookieFrameSlack")]
    internal static extern ref int RetainedFrameSlack(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieYieldDispatcher")]
    internal static extern ref Func<bool>? YieldDispatcher(Window? declaringType);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieTextSource")]
    internal static extern ref Func<IGraphicsContext, Aprillz.MewUI.Text.ITextRenderContext?>? TextSource(UIElement? declaringType);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_retainedFrameContext")]
    private static extern ref IGraphicsContext? RetainedContext(Window owner);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieClipCovered")]
    internal static extern ref Func<UIElement, Rect, System.Numerics.Matrix3x2, bool>? ClipCovered(UIElement? declaringType);

    // Moving a viewport over a fully visible, self-clipping border cannot
    // change the child's clip. Keep the original key at either edge, and
    // whenever the node and the viewport use different coordinates.
    internal static bool IsClipCovered(UIElement element, Rect viewport, System.Numerics.Matrix3x2 transform) =>
        element is Border { ClipToBounds: true } && transform.IsIdentity && viewport.Contains(element.Bounds);

    internal static void ShareWindowText(Window window)
    {
        var uiThread = Environment.CurrentManagedThreadId;
        TextSource(null) = context =>
        {
            // Native layouts belong to the DirectWrite factory, not to the
            // D2D target. Borrow only for a nested draw at the same DPI.
            if (Environment.CurrentManagedThreadId != uiThread || RetainedContext(window) is not { } main ||
                ReferenceEquals(main, context) || context.GetType() != main.GetType() ||
                context.DpiScale != main.DpiScale ||
                context.GetType().FullName != "Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsContext")
                return null;
            return main.Text;
        };
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieClipOpacity")]
    internal static extern ref Func<IGraphicsContext, Rect, bool>? ClipOpacity(UIElement? declaringType);

    internal static bool ClipNativeOpacity(IGraphicsContext context, Rect reach)
    {
        // Direct2D clears and blends an unbounded layer for every dimmed
        // icon + counter. Intersect the existing clip with the group's ink,
        // including a margin for snapping. A popup scales around its anchor,
        // while the retained scene reports the reach in surface coordinates.
        var transform = context.GetTransform();
        if (reach.IsEmpty || transform.M11 < .01f || transform.M22 < .01f || transform.M12 != 0 || transform.M21 != 0 ||
            !double.IsFinite(reach.X + reach.Y + reach.Width + reach.Height)) return false;
        var area = reach.Inflate(2, 2);
        context.Save();
        context.IntersectClip(new Rect((area.X - transform.M31) / transform.M11, (area.Y - transform.M32) / transform.M22,
            area.Width / transform.M11, area.Height / transform.M22));
        return true;
    }

    internal static void EnableLiveGlass(bool enabled)
    {
        BeforeReplay(null) = enabled ? static (element, context) =>
        {
            if (element is ModalDialog dialog) dialog.CaptureLiveGlass(context);
            else if (element is ChatPopupLayer popup) popup.CaptureLiveGlass(context);
            else if (element is WaveCommentPreview comment) comment.CaptureLiveGlass(context);
            else if (element is ShellHeader.BackdropLayer header) header.CaptureLiveGlass(context);
            else if (element is GlassToolGroup tool)
            {
                tool.CaptureLiveGlass(context);
                tool.DrawLiveGlass(context);
            }
            else if (element is GlassCard card) card.DrawLiveGlass(context);
            else if (element is PresentationRoot root && root.FindVisualRoot() is Window window)
            {
                if (OperatingSystem.IsLinux()) OpenGlBackdropCopy.ObserveFrame();
                LiveGlassBackdrop.WarmInFrame(window, context);
            }
        } : null;
        PopupDamage(null) = enabled ? LiveGlassBackdrop.ExpandDamage : null;
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieBeforeReplay")]
    private static extern ref Action<UIElement, IGraphicsContext>? BeforeReplay(UIElement? declaringType);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookiePopupDamage")]
    private static extern ref Action<Window, IReadOnlyList<Rect>, Action<Rect>, List<Rect>, List<UIElement?>, bool>?
        PopupDamage(Window? declaringType);

    internal static bool IsRecording(IGraphicsContext context) => context.GetType().Name == "RenderDataRecorder";

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "_renderCullViewport")]
    private static extern ref Rect? CullViewport(UIElement? declaringType);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "PookieCaptureDepth")]
    private static extern ref int CaptureDepth(UIElement? declaringType);

    internal static CaptureScope CaptureViewport(IRenderSurface surface)
    {
        var previous = CullViewport(null);
        CaptureDepth(null)++;
        CullViewport(null) = new Rect(0, 0, surface.PixelWidth / surface.DpiScale, surface.PixelHeight / surface.DpiScale);
        return new(previous);
    }

    internal readonly struct CaptureScope(Rect? previous) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            CullViewport(null) = previous;
            CaptureDepth(null)--;
        }
    }
}
