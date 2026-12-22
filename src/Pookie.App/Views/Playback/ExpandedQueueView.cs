using Pookie.Localization;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Retains queue rows by occurrence and preserves the viewport across edits and pagination.</summary>
internal sealed class ExpandedQueueView(Func<Window> window, ArtworkPresenter covers,
    Dictionary<ScrollViewer, SmoothScroll> smoothScrolls, Func<CompactTrackRow> createRow,
    Action<CompactTrackRow, SoundCloudTrack?> bindRow, Func<bool> artworkPaused,
    Func<bool> active, Func<bool> fullyVisible, Func<bool> showing) : IDisposable
{
    internal ItemsControl List { get; private set; } = null!;
    internal readonly Dictionary<Grid, CompactTrackRow> Rows = [];
    internal SoundCloudTrack[] Upcoming { get; private set; } = [];
    private bool disposed;
    private readonly PaginationItems expandedQueueSource = new(LoadingRowStyle.Compact, item => ((QueueBlock)item).Key);
    internal readonly Dictionary<QueueRowMotion, QueueBlock?> Blocks = [];
    private readonly Dictionary<string, double> expandedQueuePositions = [];
    internal QueueBlock[] Data { get; private set; } = [];
    private HashSet<string> expandedNewKeys = [];
    private long expandedQueueChangedAt;
    internal ScrollViewer Scroll { get; private set; } = null!;
    internal QueueRowAnimation Animation { get; private set; } = null!;
    internal QueueEdgeFade Fade { get; private set; } = null!;
    internal (string Key, double Y)? Anchor { get; private set; }
    internal bool Following { get; private set; } = true;
    private bool expandedQueueLayoutQueued;
    private string? expandedCurrentKey;
    private long expandedSourceVersion = -1;
    private bool expandedRowsNeedCleanup;
    internal FrameworkElement Build(ExpandedPlayerBackdrop backdrop)
    {
        List = new ItemsControl().ItemsLayout(new RowsLayout()).Background(Color.Transparent)
            .BorderThickness(0).Padding(0).ItemPadding(new Thickness(0));
        List.ItemsSource = expandedQueueSource.View;
        Animation = new QueueRowAnimation(List.InvalidateVisual);
        List.ItemTemplate = new DelegateTemplate<QueueBlock>(context =>
        {
            var row = createRow();
            if (covers.Layers.TryGetValue(row.Cover, out var cover)) cover.SetLoadingMotionPaused(artworkPaused());
            var label = new TextBlock().FontSize(12).SemiBold().Foreground(TextAppearance.Secondary);
            var title = new TextBlock().FontSize(22).Bold().Foreground(Color.White).TextTrimming(TextTrimming.CharacterEllipsis);
            var heading = new StackPanel().Vertical().Spacing(5).Margin(8, 26, 8, 18).Children(label, title);
            // Cache the stationary contents, not the translating wrapper. Text,
            // icons and artwork then move as one bitmap during queue edits.
            var root = new Grid().Columns("*").Rows("Auto").Children(row.Root, heading).Cached();
            var motion = new QueueRowMotion(Animation).Content(root);
            Rows[row.Root] = row; Blocks[motion] = null;
            context.Register("motion", motion); context.Register("row", row.Root);
            context.Register("heading", heading); context.Register("label", label); context.Register("title", title);
            return motion;
        }, (_, block, _, context) =>
        {
            var motion = context.Get<QueueRowMotion>("motion");
            Blocks[motion] = block;
            var spacer = block.Kind == QueueBlockKind.Spacer;
            motion.Height = spacer ? ExpandedQueueEdgeSpace : double.NaN;
            ((Grid)motion.Content!).IsVisible = !spacer;
            // Layout/binding refreshes for the same retained item must not stop
            // an in-flight translation (for example when its artwork arrives).
            if (motion.RetainedKey != block.Key)
                RetargetExpandedQueueRow(motion, block);
            motion.RetainedKey = block.Key;
            var row = Rows[context.Get<Grid>("row")];
            row.Root.IsVisible = block.Kind == QueueBlockKind.Track;
            row.EntryId = block.EntryId;
            bindRow(row, block.Track);
            context.Get<StackPanel>("heading").IsVisible = block.Kind != QueueBlockKind.Track;
            context.Get<TextBlock>("label").Text = block.Subtitle;
            context.Get<TextBlock>("label").IsVisible = block.Subtitle.Length > 0;
            context.Get<TextBlock>("title").Text = block.Title;
            context.Get<TextBlock>("title").FontSize = block.Kind == QueueBlockKind.Source ? 22 : 16;
        }, (_, _, _, context) =>
        {
            // The presenter unbinds before *every* rebind, including the same
            // retained item. Clear genuinely recycled rows after layout settles.
            Blocks[context.Get<QueueRowMotion>("motion")] = null;
            expandedRowsNeedCleanup = true;
        });
        Scroll = (ScrollViewer)List.FindVisualChild<ScrollViewer>()!;
        ((IVisualTreeHost)Scroll).VisitChildren(element =>
        {
            if (element is ScrollBar bar) { bar.Opacity = 0; bar.IsHitTestVisible = false; }
            return true;
        });
        smoothScrolls[Scroll] = new SmoothScroll(Scroll)
        {
            UserScrolling = () => { Following = false; Anchor = null; },
            // Carry an active wheel movement through the presenter's row-height corrections.
            RestoringAnchor = () => true
        };
        Scroll.SizeChanged += size =>
        {
            if (size.NewSize.Height == size.OldSize.Height) return;
            foreach (var (motion, block) in Blocks)
                if (block?.Kind == QueueBlockKind.Spacer) motion.Height = ExpandedQueueEdgeSpace;
        };
        Fade = new QueueEdgeFade(backdrop) { IsHitTestVisible = false };
        return new Grid().Columns("*").Rows("*").Children(
            new ScrollLayoutHost(RestoreExpandedQueueAnchor).Background(Color.Transparent).BorderThickness(0).Padding(0).Content(List),
            Fade);
    }

    internal void AfterLayout()
    {
        if (Anchor == null) expandedQueuePositions.Clear();
        if (!expandedRowsNeedCleanup) return;
        expandedRowsNeedCleanup = false;
        foreach (var (motion, block) in Blocks)
        {
            if (block != null || motion.RetainedKey == null) continue;
            motion.RetainedKey = null; motion.Retarget(null);
            bindRow(Rows[(Grid)((Grid)motion.Content!).Children[0]], null);
        }
    }

    // Scrollable end space lets even the first and last track reach the middle.
    private double ExpandedQueueEdgeSpace => Math.Max(1, (Scroll.ActualHeight - 64) / 2);

    internal void Follow()
    {
        Following = true;
        Anchor = null;
        smoothScrolls[Scroll].Stop();
        // A focused virtual row can retain its old bounds while it is off screen.
        if (active() && expandedCurrentKey != null)
            List.ScrollIntoView(Array.FindIndex(Data, block => block.Key == expandedCurrentKey));
        List.InvalidateMeasure();
    }

    private bool RestoreExpandedQueueAnchor()
    {
        if (!showing() || Scroll.ViewportHeight <= 0) return false;
        var target = Anchor;
        if (Following && expandedCurrentKey != null)
            target = (expandedCurrentKey, Scroll.ViewportHeight / 2);
        if (target is not { } anchor) return false;
        var row = Blocks.FirstOrDefault(pair => pair.Value?.Key == anchor.Key).Key;
        if (row == null)
        {
            var index = Array.FindIndex(Data, block => block.Key == anchor.Key);
            if (index < 0) { Anchor = null; return false; }
            List.ScrollIntoView(index);
            return true;
        }
        var y = Following ? row.Bounds.Center.Y : row.Bounds.Y;
        var delta = y - Scroll.Bounds.Y - anchor.Y;
        var scale = window().DpiScale;
        if (Math.Abs(delta) * scale <= .5) { Anchor = null; return false; }
        var before = Scroll.VerticalOffset;
        // Row bounds use the pixel-snapped offset, even while wheel input is fractional.
        var renderedOffset = LayoutRounding.RoundToPixel(before, scale);
        var offset = LayoutRounding.RoundToPixel(renderedOffset + delta, scale);
        smoothScrolls[Scroll].CorrectLayoutOffset(offset - before);
        if (Scroll.VerticalOffset == before) { Anchor = null; return false; }
        return true;
    }

    private void RequestExpandedQueueLayout()
    {
        if (expandedQueueLayoutQueued) return;
        expandedQueueLayoutQueued = true;
        window().FrameRendered += CompleteExpandedQueueLayout;
        window().InvalidateVisual();
    }

    private void CompleteExpandedQueueLayout()
    {
        window().FrameRendered -= CompleteExpandedQueueLayout;
        Application.Current.Dispatcher!.BeginInvoke(() =>
        {
            expandedQueueLayoutQueued = false;
            if (!disposed) List.InvalidateMeasure();
        });
    }

    private bool QueueEntryIsNew(QueueBlock block) => fullyVisible() &&
        Environment.TickCount64 - expandedQueueChangedAt < 500 && expandedNewKeys.Contains(block.Key);

    private void RetargetExpandedQueueRow(QueueRowMotion motion, QueueBlock block)
    {
        motion.Retarget(expandedQueuePositions.TryGetValue(block.Key, out var y) ? y : null, QueueEntryIsNew(block));
    }

    internal void Refresh(PlaybackQueue playbackQueue, string queueOriginTitle, string queueOriginKind)
    {
        if (List == null) return;
        var state = playbackQueue.Snapshot;
        var (data, currentKey, upcoming) = ExpandedQueueItems.From(state, queueOriginTitle, queueOriginKind);
        Upcoming = upcoming;
        if (Data.SequenceEqual(data)) return;
        // Resolving audio can replace track metadata without changing queue order.
        // Rebind the retained rows without restarting their ongoing movement.
        if (Data.Select(block => block.Key).SequenceEqual(data.Select(block => block.Key)))
        {
            Data = data;
            expandedQueueSource.SetData(data);
            RequestExpandedQueueLayout();
            return;
        }
        expandedQueuePositions.Clear();
        if (fullyVisible())
        {
            foreach (var (motion, block) in Blocks)
                if (block != null) expandedQueuePositions[block.Key] = motion.VisualY;
        }
        Animation.Begin(460);
        var currentChanged = expandedSourceVersion != state.SourceVersion || expandedCurrentKey != currentKey;
        if (!currentChanged && !Following && Anchor == null)
        {
            var visible = Blocks.Where(pair => pair.Value is { Kind: not QueueBlockKind.Spacer } &&
                pair.Key.Bounds.Bottom > Scroll.Bounds.Y && pair.Key.Bounds.Y < Scroll.Bounds.Bottom)
                .OrderBy(pair => pair.Key.Bounds.Y).FirstOrDefault();
            if (visible.Key != null) Anchor = (visible.Value!.Key, visible.Key.Bounds.Y - Scroll.Bounds.Y);
        }
        expandedNewKeys = data.Select(block => block.Key).Except(Data.Select(block => block.Key)).ToHashSet();
        expandedQueueChangedAt = Environment.TickCount64;
        expandedCurrentKey = currentKey; expandedSourceVersion = state.SourceVersion;
        Data = data;
        expandedQueueSource.SetData(data);
        if (currentChanged) Follow();
        foreach (var (motion, block) in Blocks)
            if (block != null) RetargetExpandedQueueRow(motion, block);
        List.InvalidateMeasure();
        RequestExpandedQueueLayout();
    }

    internal void PauseArtwork(bool paused)
    {
        foreach (var row in Rows.Values)
            if (covers.Layers.TryGetValue(row.Cover, out var cover)) cover.SetLoadingMotionPaused(paused);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        window().FrameRendered -= CompleteExpandedQueueLayout;
        foreach (var row in Blocks.Keys) row.Dispose();
        Animation.Dispose();
        Fade.Dispose();
    }
}
