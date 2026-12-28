# MewUI private application extension

Pookie restores the official MewUI 0.23.0 packages from NuGet. The patcher
verifies the package assembly version and source revision before rewriting
private build outputs. No source checkout or local package feed is needed.

On device loss the pinned Direct2D factory releases just the render target
before clearing its window map. The patch uses the same native cleanup as
normal window eviction, including the target bitmap, swap chain and composition
handles. Pookie drops the affected window contexts at the next outer frame,
after the active draw has finished.

On Windows the Direct2D patch lets the host pass a high-performance DXGI
adapter to the first D3D11 device creation attempt. If that fails, MewUI
retries its default hardware device and retains its software fallback. The
host holds the adapter until shutdown. The display log queries the actual
device retained by the window. Set `POOKIE_GPU=system` to skip the preference.
The Win32 pump still schedules animations at the monitor refresh rate. To
avoid waiting twice on the UI thread, the window swap chain uses sync interval
zero under desktop composition. Set `POOKIE_DXGI_SYNC=1` for the upstream wait.
For an active, uncapped VSync window, `WindowCadence` aligns the pump to
the compositor only when its rate matches the monitor. Other displays keep
their own period. At 90 Hz and above a short, input-interruptible wait can
use part of the existing frame budget before a swap. Late frames go through
immediately. `POOKIE_NO_CLOCK=1` disables the timing hooks for comparisons.

Linux desktop launchers can honor `PrefersNonDefaultGPU`. For direct launches
the host asks switcheroo-control for the non-default GPU environment before
GLX initialization. Existing driver overrides take precedence. If the service
is missing or blocked, Pookie keeps the launcher environment. `POOKIE_GPU=system`
skips the application request and preserves any launcher selection.

The build exposes MewUI's existing `ChildAlpha` getter to derived controls
and keeps its `TransitionSlot` override at the same accessibility. The
expanded player's moving panel and lyrics use this per-draw fade to avoid
compositing a separate viewport-sized opacity surface over the Canvas video.

The public ShaderFilter API runs a shared two-input glass filter for live
backdrops. A single capture supplies the sharp and blurred inputs for all
three header cards. The card bounds are transformed into capture pixels
on every geometry change. Scratch textures belong to the capture and are
released with it. Unsupported renderers retain the blur and tint fallback.
The Linux renderer bounds the header capture to 1024 pixels on its long
side. The clip, glyphs and rim remain at native resolution. A GL scope
restores the parent framebuffer, viewport, clip, program and texture state
after the filter graph finishes inside a frame.

The upstream X11 offscreen frame session now drains `TextCache.ReleasePendingDeletes()`.
On GNOME Wayland, the active output mode from Mutter supplies the refresh
rate for animation and invalidation. The rate follows the monitor showing
the largest part of the window. While the window is entirely offscreen or
the mode is unavailable, the last known rate remains in effect.
XWayland's virtual screen can otherwise report 15 Hz for
a physical 155 Hz display. Once Mutter supplies a rate, the loop uses that
rate and the X11 window requests immediate GLX presentation. This avoids
waiting a second time for vblank while the Wayland compositor handles display.
A zero override preserves MewUI's XRandR lookup and swap interval.
Linux builds use the reported refresh rate for invalidation above 60 Hz and
keep the original 16 ms interval when the rate is lower or unknown.
Idle windows keep the same event-driven loop.

XInput2 reports cumulative scroll values across X11 windows. The X11 patch
refreshes the device cache on `EnterNotify` and seeds each scroll axis from
the matching valuator in the same `XIQueryDevice` result. This preserves
the first wheel or touchpad movement without counting input in other windows.
To check on XWayland, scroll another X11 window before launching Pookie so
the master pointer advertises scroll axes. Start midway down a long Pookie
page, scroll the other window several screens, then move back and scroll one
notch in the opposite direction. Only that last notch should move the page.

The X11 window uses MewUI's retained frame surface throughout page changes,
scrolling, modal transitions and idle repaints. Switching presentation targets
mid-gesture can leave the next partial repaint with an older frame.
Fullscreen video, expansion over a stationary page and the opaque queue
slide over a static gradient share a per-window fast path when there are no
dialogs or popups. During expansion a GPU view of the last retained page
supplies the shrinking area above the player. The app drops that view on
reversal, completion, resize, DPI change or surface replacement. The fast
path draws into the X11 window target, invalidating both the retained
target identity and the presented frame. Returning to the normal path forces a
full repaint before partial updates can resume.

On X11, MewVG extends filtered glyph quads one texel beyond the ink.
The stock atlas shares a single transparent texel between neighbours, so
linear filtering at a fractional scale can pick up the next glyph's edge.
The Linux build reserves two clear texels between adjacent glyphs and
between shelves. The outer border, text advances and glyph sizes stay
unchanged. This keeps the active lyric zoom sharp without caching whole rows.

`MewUiPatch.targets` patches a private Core assembly copy under the consumer's
obj directory for offscreen rendering, window frame scheduling and compatibility emoji
presentation in standard text controls. Compile, runtime
copying and publishing use that copy. NuGet's cache is untouched. Mono.Cecil is a
build dependency only. On macOS the build also patches its private copy of
MewVG.Metal 0.11.1 so scratch textures use a storage mode supported by the GPU.

The extension checks the exact source SHA in `AssemblyInformationalVersion` and
its target methods. Update that guard only after reviewing a new upstream revision.
Inspected source: https://github.com/aprillz/MewUI/tree/8dca070e732989d33e18a095d7b8e7e1070a0619
Upstream license: `licenses/MIT.txt`.

The frame hook exposes the original dirty areas and their owners. A glass
popup can reuse its source when only its foreground changed. Unknown damage
or overlapping live filters require a fresh capture. Expanded regions enter
`RenderScene.AddDirtyRect(Rect, UIElement?)` with a null source. Pookie's
repaint shortcut can toggle dirty regions in release builds without enabling
the rest of DevTools.

## Offscreen rendering fixes

On Direct2D the copy used by the glass shader must match the current
target's alpha mode. The opaque window and translucent intermediate surfaces
use different modes. Only the subsequent image draw converts to the filter
format. A capture inside an unfinished layer still uses the replay fallback.
The source-blur cache is owned by the snapshot and expires on every capture.

Device contexts can supply their own clip layers. Other render targets
keep explicit layers. Native opacity groups with a known axis-aligned ink
extent are clipped to that extent plus a guard band. Nested bitmap draws
restore the outer text antialias mode and can borrow a matching DirectWrite
run from the same window and DPI for the duration of a synchronous draw.
Private fonts registered by Pookie already include the face list, so the
DirectWrite registration loop can skip rescanning the directory.

`WindowPresentation` scopes the thread-local cull viewport for secondary surfaces.
Offscreen captures scope the cull viewport to their target surface, as the framework's
window frame does, then restore it. No runtime reflection is used for these paths.
The thread-local capture scope also suppresses window visibility/cache notifications
inside `UIElement.Render`: clipping an element out of a small glass capture must not
mark it culled in the actual window or dispose its live bitmap cache.
The direct-render opacity group also uses that viewport in surface coordinates,
without applying the current transform a second time. This keeps translated,
cropped captures of partially transparent menus and tooltips inside their target.

Opacity changes invalidate retained composition as well as state. A child at
zero opacity is omitted from its parent's plan and can be marked culled; a
state-only repaint stops there, leaving hover overlays, confirmation buttons and
incoming tab pages invisible until an unrelated layout. Composition invalidation
brings the child back without remeasuring the window on every fade frame. The
patch checks the pinned opacity branch and enum values before changing it.

## Windows resize and wheel input

The main window can coalesce the first paint after a track-page resize with
pending wheel input. A native dispatcher timer releases the paint when no input
arrives. During this interval the dispatcher keeps work queued and suppresses
its own repost, so native input and the timer can run before another batch.
Releasing the interval posts the wake again. The frame completion hook runs
after the window's outer present, which
allows Pookie to schedule comment and backdrop updates between presented frames
and lets the live probe include presentation in its latency measurement.
The Direct2D main window also keeps spare pixels in its intermediate frame
surface so nearby resize dimensions can retain its renderer and text runs.
Presentation copies the actual client rectangle at its original pixel scale.

## Text measurement

Short labels can reuse the engine's existing 256-entry content cache across
measure and render slots. This is limited to non-transient TextBlockBase
requests of up to 256 UTF-16 code units with no inline objects after emoji
substitution. The cache still checks the complete snapshot for equality.
Editing controls and longer passages keep their owner-scoped layouts.

On Windows, `PookieTextAdvances` can reuse a matching DirectWrite run within
a frame. The key checks font identity, scale, spacing, font registry and
fallback versions, and the full text. It stores only numeric prefix widths
and text, never native resources or references to a caller's spans. The UI
thread keeps up to 4096 short-run code units and one longer run up to 32768
units until the frame is rendered. The original implementation handles every
miss and calculates line breaks and caret positions for each new layout.

`PookieTextSize` applies to the Direct2D measurement context's untrimmed,
unconstrained single-line size query. In 0.23 this overload always uses
infinite width. The patch checks that the width argument remains unused.
The UI thread can reuse up to 256 sizes and 8192 UTF-16 code units within
one frame, with exact comparisons of the font, scale, text and both font
versions. A miss runs the original method. Neither callback stores a
DirectWrite layout. The Windows chrome fixture verifies layout sizes,
line breaks, caret positions and hit tests with both callbacks on and off.

## Layout and scrolling

Small discrepancies in relative origins from fractional DPI are normalized
in the retained placement and cache keys. On Windows, a fully visible
`Border` with `ClipToBounds` already clips its children within its bounds.
`PookieClipCovered` omits the redundant viewport rectangle from the lookup
key for that case only. Partially visible and transformed borders retain the
original key. Replay, damage, subtree versions and pixel placement still use
the original MewUI paths.

Grid measure, placement, offsets and final sizes traverse read-only
definition lists by index to avoid boxed enumerators. The four cell-group
predicates pass their constraint flag and unit directly to the same loop.
The patch checks the pinned predicates and loop shapes before rewriting.
`PookieUseViewportWidth` is for templated lists with a finite, non-scrolling
horizontal viewport. Natural-width controls keep the text measurement pass.
Set `PookieEstimatedRowHeight` before assigning a variable rows layout to
seed the first estimate for tall music rows. Measured item heights take
over as usual and the overscan remains unchanged.

Chat scroll anchors and the animated composer are reconciled in `ChatViewport`'s
arrange pass. There is no injected Window callback or pre-scene field.
`ViewportStackPanel` exposes realized rows through the public visual-tree contract
and keeps every row in Panel's logical tree. Its viewport clip, hit testing and tab
stops follow the realized set. Initial root attachment and detachment visit all rows.
It does not access the framework's internal virtualization flag.

## Application emoji presentation

`ChatEmojiEditor` uses public `MultiLineTextBox.Extensions`: an element generator
provides emoji objects, and a line transformer applies combining-mark protection
and preserves existing music inlines. Its native check temporarily disables the
compatibility hook and verifies artwork metrics, selection, backspace and undo.
The shared projection never rewrites document text.

The remaining hook is needed for unchanged standard labels and single-line
`TextBox` controls, which do not expose an equivalent public inline-object pipeline
in the pinned revision. It remains a compatibility extension, not a rendering fix.

The core assembly `Aprillz.MewUI` receives an optional typed static delegate on
`TextLayoutRequest`. `ManagedTextEngine.CreateLayout` and `GetOrCreateLayout`
apply that delegate before measuring, caching or drawing a request. Ownerless
content-cache helpers fall back to uncached layouts when inlines are present,
as required by the engine; owner-backed controls retain normal caching. Pookie sets
it once during startup through a static `UnsafeAccessor`; no reflection or dynamic
code generation is used. This keeps the existing graphics factory and backend
capabilities intact and allows the same presentation in ordinary labels, styled
runs, menus and single/multiline editors.

`ApplicationEmojiText` adds artwork inlines for recognized whole Unicode emoji
sequences. It retains source text, UTF-16 indices and existing music inlines.
Objects and scanned text are bounded separately; requests without emoji are
returned unchanged. Decoded images and renderer textures retain their independent
192-entry budgets. The patch introduces no dependency on Pookie into MewUI: an
unset delegate leaves its behavior unchanged.

`--chat-emoji-ui-smoke-test --no-audio` exercises the hook through ordinary native
TextBox/TextBlock controls as well as the composer, search and reply surfaces.
`ApplicationEmojiTextTests` covers styled runs, source slices, existing inline
objects and unchanged Unicode text. Review this extension on every MewUI update.
