# MewUI private application extension

Pookie restores the official MewUI 0.23.0 packages from NuGet. The patcher
verifies the package assembly version and source revision before rewriting
private build outputs. No source checkout or local package feed is needed.

The build exposes MewUI's existing `ChildAlpha` getter to derived controls
and keeps its `TransitionSlot` override at the same accessibility. The
expanded player's moving panel uses this per-draw fade to avoid compositing
a separate viewport-sized opacity surface over the Canvas video.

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
Linux builds patch the X11 invalidation interval to use the reported refresh rate
above 60 Hz. The backend keeps its original 16 ms interval at 60 Hz or below and
when XRandR cannot report the rate. Idle windows keep the same event-driven loop.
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

The frame hook adapts the one-argument dirty-rectangle callback to
`RenderScene.AddDirtyRect(Rect, UIElement?)` with a null source. Pookie's
repaint shortcut can toggle dirty regions in release builds without enabling
the rest of DevTools.

## Offscreen rendering fixes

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

## Application layout without framework extensions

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
