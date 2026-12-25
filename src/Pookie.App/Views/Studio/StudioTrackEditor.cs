using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;

namespace Pookie.App;

// The shell owns the modal. Each opening owns just one track's fields and scroll motion.
internal sealed class StudioTrackEditor
{
    private readonly WindowSettings options;
    private readonly ObservableValue<int> tab = new(0);
    private readonly Border header;
    // As in the playlist editor, measure the pages at natural height while the
    // outer frame resizes. A stretched border would constrain the outgoing page.
    private readonly StackPanel body = new StackPanel().Vertical();
    private readonly PlaylistEditorFrame frame;
    private readonly FadingAction reveal;
    private readonly List<SmoothScroll> motions = [];
    private Window? owner;
    private DialogPageDeck? pages;
    private Action? finished;
    internal ModalDialog Dialog { get; }
    internal Button CloseButton { get; }
    internal Button Done { get; }
    internal StackPanel Tabs { get; }
    internal bool Animating => frame.Resizing || pages?.Animating == true || reveal.Animating;

    internal StudioTrackEditor(WindowSettings options)
    {
        this.options = options;
        Tabs = EditorForm.Tabs(tab, SelectTab, "playlist.edit.basics", "playlist.releaseType.release");
        Done = EditorForm.CheckButton(UiText.Get("common.done"), () => Close());
        reveal = new FadingAction(Done).Width(44).Height(44);
        header = EditorForm.Header(Tabs, reveal);
        var content = new DockPanel().LastChildFill().Children(header.DockTop(), body);
        var card = new GlassCard { HoverEnabled = false, ResizeInProgress = () => frame?.Resizing == true }
            .CornerRadius(24).Padding(0).Child(new Border().Background(Color.Transparent).BorderThickness(0)
                .CornerRadius(24).ClipToBounds().Child(content));
        frame = new PlaylistEditorFrame(card);
        frame.Initialize();
        CloseButton = TrackButtons.Icon(Icons.View("x", 20), () => Close(), TrackButtons.Glass).Top()
            .Hint(UiText.Get("common.close"));
        ((MaterialTrackButton)CloseButton).UseLightGlassFinish();
        Dialog = new ModalDialog(frame, header, CloseButton, staticBackdrop: true, cacheTransition: true,
            backdropTint: TrackDialogChrome.MatteTint, glassSurface: card, refreshTransition: () => Animating,
            glassMaximumHeight: PlaylistEditorFrame.MaximumHeight, transitionMaximumHeight: PlaylistEditorFrame.MaximumHeight)
        {
            DismissRequested = () => Close(),
            Closed = Release
        };
        Dialog.SizeChanged += e =>
        {
            if (Dialog.IsOpen) Fit(e.NewSize, false);
        };
    }

    internal void Show(Window window, FrameworkElement basic, FrameworkElement release, Action onClosed)
    {
        finished = onClosed;
        owner = window;
        tab.Value = 0;
        pages = new DialogPageDeck(PlaylistEditorFrame.MotionEasing, Scroll(basic), Scroll(release));
        body.Add(pages);
        SetChanged(false);
        Fit(window.ClientSize, false);
        Dialog.Show();
        if (!Dialog.IsOpen) Release();
    }

    internal void SetChanged(bool dirty)
    {
        reveal.Show(dirty, animate: Dialog.IsOpen && !Dialog.Running);
        TrackButtons.SetAvailability(Done, dirty, false);
    }

    private void SelectTab(int index)
    {
        if (pages == null || owner == null || tab.Value == index) return;
        motions[tab.Value].Stop();
        tab.Value = index;
        pages.Show(index);
        Fit(owner.ClientSize, !Dialog.Running);
        header.Focus();
    }

    private void Fit(Size size, bool animate)
    {
        if (pages?.PageContent(tab.Value) is ScrollViewer { Content: FrameworkElement selected })
            EditorForm.Fit(size, frame, header, pages, selected, animate);
    }

    private ScrollViewer Scroll(FrameworkElement child)
    {
        var scroll = EditorForm.Scroll(child);
        var motion = new SmoothScroll(scroll) { Enabled = options.Preferences.SmoothScrolling && !DesktopMotion.PrefersReducedMotion() };
        motions.Add(motion);
        // The scrollbar consumes wheel notches before they reach its viewer.
        ((IVisualTreeHost)scroll).VisitChildren(element =>
        {
            if (element is not ScrollBar { Orientation: Orientation.Vertical } bar) return true;
            bar.MouseWheel += e =>
            {
                if (!e.Handled && e.Delta.Y != 0) e.Handled = motion.ScrollWheel(e.Delta.Y);
            };
            return false;
        });
        return scroll;
    }

    internal void Close(bool immediate = false)
    {
        if (finished == null) return;
        foreach (var motion in motions) motion.Stop();
        Dialog.Close(immediate);
    }

    private void Release()
    {
        if (finished is not { } notify) return;
        finished = null;
        owner = null;
        frame.Freeze();
        reveal.Show(false, animate: false);
        foreach (var motion in motions) motion.Dispose();
        motions.Clear();
        if (pages != null)
        {
            body.Remove(pages);
            pages.Dispose();
            pages = null;
        }
        notify();
    }
}
