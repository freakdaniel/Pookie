using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;

namespace Pookie.App;

// Copy the part of the window already painted below the popup. A framebuffer
// blit can downsample in the same operation without transferring pixels to CPU.
internal static unsafe partial class OpenGlBackdropCopy
{
    private static long nextRenderSample;

    // Sample while the X11 window context is current. FramePresented runs
    // after the swap, when the backend has already released that context.
    internal static void ObserveFrame()
    {
        var now = Environment.TickCount64;
        if (now < nextRenderSample) return;
        nextRenderSample = now + 60_000;
        if (GetCurrentContext() == 0) return;
        var error = GetError();
        var log = Pookie.Logging.AppLog.For("Pookie.Display");
        if (error != 0) log.Warning("Ошибка OpenGL 0x{Error:X}", error);
        log.Debug("Память процесса rss_mb={Resident} managed_mb={Managed}",
            Environment.WorkingSet / 1048576, GC.GetTotalMemory(false) / 1048576);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "FlushQueuedDraws")]
    private static extern void FlushQueuedDraws(
        [UnsafeAccessorType("Aprillz.MewUI.Rendering.MewVG.MewVGX11GraphicsContext, Aprillz.MewUI.Backend.MewVG.X11")] object context, bool keepClips);

    internal static bool TryCopy(IGraphicsContext context, IRenderSurface destination, Rect pixels)
    {
        if (!OperatingSystem.IsLinux() || GetCurrentContext() == 0 || destination is not IExternalWritableGpuSurface writable)
            return false;
        if (context.GetType().FullName != "Aprillz.MewUI.Rendering.MewVG.MewVGX11GraphicsContext") return false;

        // MewVG queues drawing until flush. This is its own mid-frame flush,
        // which preserves the transform and clip for the commands that follow.
        FlushQueuedDraws(context, keepClips: true);
        var draw = Get(0x8CA6);
        var read = Get(0x8CAA);
        var texture = Get(0x8069);
        int* viewport = stackalloc int[4];
        GetIntegers(0x0BA2, viewport);
        if (pixels.Right > viewport[2] || pixels.Bottom > viewport[3] || Get(0x80A9) > 0) return false;
        var scissor = IsEnabled(0x0C11);
        try
        {
            using var write = writable.BeginExternalWrite();
            BindFramebuffer(0x8CA8, (uint)draw);
            Disable(0x0C11);
            Blit((int)pixels.X, viewport[3] - (int)pixels.Bottom,
                (int)pixels.Right, viewport[3] - (int)pixels.Y,
                0, 0, destination.PixelWidth, destination.PixelHeight, 0x4000, 0x2601);
        }
        finally
        {
            BindFramebuffer(0x8CA9, (uint)draw);
            BindFramebuffer(0x8CA8, (uint)read);
            Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            BindTexture(0x0DE1, (uint)texture);
            if (scissor != 0) Enable(0x0C11);
        }
        writable.MarkExternalContentChanged();
        return true;
    }

    // MewUI 0.23 runs filters in the caller's current GL context, including
    // mid-frame. The shader pass leaves its viewport, blending and texture
    // bindings active. A partial window clip must not clip the scratch pass.
    internal readonly ref struct FilterScope
    {
        private readonly bool active;
        private readonly int draw, read, program, vao, activeTexture, texture0, texture1;
        private readonly (int X, int Y, int Width, int Height) viewport, scissor;
        private readonly (float R, float G, float B, float A) clear;
        private readonly (int R, int G, int B, int A) mask;
        private readonly byte enabled;

        internal FilterScope(bool linux)
        {
            if (!linux || GetCurrentContext() == 0) return;
            active = true;
            draw = Get(0x8CA6); read = Get(0x8CAA);
            program = Get(0x8B8D); vao = Get(0x85B5);
            activeTexture = Get(0x84E0);
            ActiveTexture(0x84C0); texture0 = Get(0x8069);
            ActiveTexture(0x84C1); texture1 = Get(0x8069);
            ActiveTexture(0x84C0);
            int* value = stackalloc int[4];
            GetIntegers(0x0BA2, value); viewport = (value[0], value[1], value[2], value[3]);
            GetIntegers(0x0C10, value); scissor = (value[0], value[1], value[2], value[3]);
            GetIntegers(0x0C23, value); mask = (value[0], value[1], value[2], value[3]);
            float* rgba = stackalloc float[4];
            GetFloats(0x0C22, rgba); clear = (rgba[0], rgba[1], rgba[2], rgba[3]);
            for (var i = 0; i < Capabilities.Length; i++)
            {
                if (IsEnabled(Capabilities[i]) == 0) continue;
                enabled |= (byte)(1 << i);
                Disable(Capabilities[i]);
            }
            ColorMask(1, 1, 1, 1);
        }

        // Blend, depth, stencil, scissor and face culling.
        private static ReadOnlySpan<uint> Capabilities => [0x0BE2, 0x0B71, 0x0B90, 0x0C11, 0x0B44];

        /// <summary>Restores the OpenGL bindings and render state captured on entry.</summary>
        public void Dispose()
        {
            if (!active) return;
            BindFramebuffer(0x8CA9, (uint)draw);
            BindFramebuffer(0x8CA8, (uint)read);
            Viewport(viewport.X, viewport.Y, viewport.Width, viewport.Height);
            Scissor(scissor.X, scissor.Y, scissor.Width, scissor.Height);
            ClearColor(clear.R, clear.G, clear.B, clear.A);
            ColorMask((byte)mask.R, (byte)mask.G, (byte)mask.B, (byte)mask.A);
            BindVertexArray((uint)vao);
            UseProgram((uint)program);
            ActiveTexture(0x84C1); BindTexture(0x0DE1, (uint)texture1);
            ActiveTexture(0x84C0); BindTexture(0x0DE1, (uint)texture0);
            ActiveTexture((uint)activeTexture);
            for (var i = 0; i < Capabilities.Length; i++)
                if ((enabled & (1 << i)) != 0) Enable(Capabilities[i]); else Disable(Capabilities[i]);
        }
    }

    [LibraryImport(Library, EntryPoint = "glActiveTexture")] private static partial void ActiveTexture(uint unit);
    [LibraryImport(Library, EntryPoint = "glBindVertexArray")] private static partial void BindVertexArray(uint array);
    [LibraryImport(Library, EntryPoint = "glUseProgram")] private static partial void UseProgram(uint program);
    [LibraryImport(Library, EntryPoint = "glScissor")] private static partial void Scissor(int x, int y, int width, int height);
    [LibraryImport(Library, EntryPoint = "glColorMask")] private static partial void ColorMask(byte red, byte green, byte blue, byte alpha);
    [LibraryImport(Library, EntryPoint = "glClearColor")] private static partial void ClearColor(float r, float g, float b, float a);
    [LibraryImport(Library, EntryPoint = "glGetFloatv")] private static partial void GetFloats(uint name, float* value);
    private static int Get(uint name) { int value = 0; GetIntegers(name, &value); return value; }
    private const string Library = "libGL.so.1";
    [LibraryImport(Library, EntryPoint = "glGetError")] private static partial uint GetError();
    [LibraryImport(Library, EntryPoint = "glGetString")] private static partial nint GetString(uint name);
    internal static string? Renderer => Marshal.PtrToStringUTF8(GetString(0x1F01)); // GL_RENDERER
    [LibraryImport(Library, EntryPoint = "glXGetCurrentContext")] internal static partial nint GetCurrentContext();
    [LibraryImport(Library, EntryPoint = "glGetIntegerv")] private static partial void GetIntegers(uint name, int* value);
    [LibraryImport(Library, EntryPoint = "glIsEnabled")] private static partial byte IsEnabled(uint capability);
    [LibraryImport(Library, EntryPoint = "glDisable")] private static partial void Disable(uint capability);
    [LibraryImport(Library, EntryPoint = "glEnable")] private static partial void Enable(uint capability);
    [LibraryImport(Library, EntryPoint = "glBindFramebuffer")] private static partial void BindFramebuffer(uint target, uint framebuffer);
    [LibraryImport(Library, EntryPoint = "glBindTexture")] private static partial void BindTexture(uint target, uint texture);
    [LibraryImport(Library, EntryPoint = "glViewport")] private static partial void Viewport(int x, int y, int width, int height);
    [LibraryImport(Library, EntryPoint = "glBlitFramebuffer")] private static partial void Blit(
        int left, int bottom, int right, int top, int destLeft, int destBottom, int destRight, int destTop, uint mask, uint filter);
}
