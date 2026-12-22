using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.App.Diagnostics;
using Pookie.App.Hosting;
using Pookie.App.Platform;

namespace Pookie.App;

internal sealed record WindowComponents(
    ObservableValue<Page> Page, ChatPageController Chats, TrackDetailController Track,
    LyricsPanelController Lyrics, ExpandedPlayerController Player, PlaybackTimeline Timeline,
    ShellMenus Menus, ShareDialog Sharing, PlaylistEditor Editor, Dictionary<ScrollViewer, SmoothScroll> Scrolls);

internal sealed record WindowEventBindings(
    Action<Func<Task>> Run, Func<bool> Disposed, Action Close, Action Prepare, Action StartMedia,
    Action Start, Func<Task> Initialize, Func<Task> RefreshPage, Action RefreshCanvas, Action RefreshHome,
    Action RefreshDpi, Action UpdateInsets, Action<double> UpdateCardSize, Action WarmPlayer,
    Action ObserveScrolling, Action ScheduleGlass, Func<DisplayMetrics, bool> PresentDirectly);

/// <summary>Connects one native window to its pages and owns subscriptions until window teardown.</summary>
internal sealed partial class WindowEventController : IDisposable
{
    private readonly Window Window;
    private readonly WindowComponents parts;
    private readonly WindowEventBindings ui;
    private readonly DispatcherTimer pageRefresh = new(TimeSpan.FromSeconds(30));
    internal WindowInputController Input { get; }
#if WINDOWS
    private readonly WindowCadence cadence;
    private readonly TextMeasurements textMeasurements;
#endif

    internal WindowEventController(Window window, WindowComponents parts, WindowInputBindings input, WindowEventBindings ui)
    {
        Window = window;
        this.parts = parts;
        this.ui = ui;
        displayRefresh = new DebouncedAction(() => ui.Run(RefreshDisplayAsync));
        Window.Loaded += Loaded;
        Window.Closed += ui.Close;
        Window.Closing += Closing;
#if WINDOWS
        cadence = new WindowCadence(Window);
        textMeasurements = new TextMeasurements(Window);
#endif
        AttachPresentation();
        Window.NativeMessage += ObserveDisplayChange;
        Window.DpiChanged += DpiChanged;
        Window.ClientSizeChanged += Resized;
        Input = new(window, parts, input);
        Window.AllowDrop = true;
        Window.DragEnter += parts.Chats.Composer.RejectOutsideDrop;
        Window.DragOver += parts.Chats.Composer.RejectOutsideDrop;
        Window.Drop += parts.Chats.Composer.RejectOutsideDrop;
        Window.Deactivated += Deactivated;
        Window.Activated += Activated;
        Window.WindowStateChanged += StateChanged;
        pageRefresh.Tick += RefreshPage;
    }

    private void Loaded()
    {
        StartupLog.Event("app.window-loaded");
        if (OperatingSystem.IsWindows()) AttachFrameRecovery();
        ui.Prepare();
        if (OperatingSystem.IsLinux()) ui.WarmPlayer();
        LinuxDesktopIdentity.Apply(Window.Handle);
        displayRefresh.Schedule();
        ui.StartMedia();
        ui.UpdateCardSize(Window.ClientSize.Width);
        ui.Start();
        parts.Chats.Session.PollTimer.Start();
        pageRefresh.Start();
        ui.Run(ui.Initialize);
    }

    private void Closing(ClosingEventArgs args)
    {
        var deferral = args.GetDeferral();
        ui.Run(() => ApplicationLifetime.DeferCloseAsync(parts.Chats.Session.BeforeCloseAsync, deferral.Complete));
    }

    private void DpiChanged(uint previous, uint current)
    {
        if (OperatingSystem.IsWindows()) ui.UpdateInsets();
        ui.RefreshDpi();
        displayRefresh.Schedule();
    }

    private void Resized(Size size)
    {
        if (OperatingSystem.IsLinux()) ui.WarmPlayer();
        displayRefresh.Schedule();
        if (parts.Editor.Dialog?.IsOpen == true) parts.Editor.Fit(animate: false);
        if (parts.Page.Value == Page.Track) parts.Track.BeginTrackResize();
        ui.UpdateCardSize(size.Width);
    }

    private void RefreshPage() => ui.Run(ui.RefreshPage);

    private void RefreshMotion()
    {
        ui.RefreshHome();
        foreach (var motion in parts.Scrolls.Values) motion.Stop();
    }

    private void Activated()
    {
        frameRecovery?.RequestRepaint();
        displayRefresh.Schedule();
        RefreshMotion();
        RefreshPage();
        parts.Track.Comments.RefreshVisibility();
        parts.Chats.Data.PollIfDue();
    }

    private void Deactivated()
    {
        frameRecovery?.Deactivated();
        parts.Chats.Overlays.Deactivate();
        RefreshMotion();
        parts.Menus.CloseAll(true);
        parts.Chats.Overlays.ClosePopups();
        parts.Track.Comments.Deactivate();
    }

    private void StateChanged(WindowState state)
    {
        ui.RefreshCanvas();
        ui.RefreshHome();
        if (state == WindowState.Minimized)
        {
            parts.Timeline.Stop();
            parts.Track.Comments.ResetPreview();
        }
        else frameRecovery?.RequestRepaint();
        if (Window.Content is UIElement content) content.InvalidateVisual();
    }

    private bool PresentDirectly() => ui.PresentDirectly(Display);

    private void AttachPresentation()
    {
        WindowPresentation.FramePresented(Window) += parts.Chats.Scroll.FramePresented;
        WindowPresentation.FramePresented(Window) += parts.Chats.Info.QueuePreviews;
        Window.FrameRendered += ui.ObserveScrolling;
        Window.FrameRendered += parts.Lyrics.UpdateFrame;
        Window.FrameRendered += parts.Menus.DismissUnfocused;
        Window.FrameRendered += parts.Chats.Overlays.Observe;
        Window.FrameRendered += ui.ScheduleGlass;
        if (OperatingSystem.IsLinux()) WindowPresentation.PresentDirectly(Window) = PresentDirectly;
        WindowPresentation.HoldFrame(Window) = OperatingSystem.IsWindows() ? HoldOrPrepareFrame : parts.Track.HoldTrackResizeFrame;
        WindowPresentation.FramePresented(Window) += parts.Track.TrackWindowFramePresented;
        if (OperatingSystem.IsWindows())
        {
            WindowPresentation.YieldDispatcher(null) = parts.Track.HoldTrackResizeFrame;
            WindowPresentation.ShareWindowText(Window);
            WindowPresentation.ClipOpacity(null) = WindowPresentation.ClipNativeOpacity;
            WindowPresentation.ClipCovered(null) = WindowPresentation.IsClipCovered;
            WindowPresentation.RetainedFrameSlack(Window) = 384;
        }
    }

    private void DetachPresentation()
    {
        WindowPresentation.FramePresented(Window) -= parts.Chats.Scroll.FramePresented;
        WindowPresentation.FramePresented(Window) -= parts.Chats.Info.QueuePreviews;
        Window.FrameRendered -= ui.ObserveScrolling;
        Window.FrameRendered -= parts.Lyrics.UpdateFrame;
        Window.FrameRendered -= parts.Menus.DismissUnfocused;
        Window.FrameRendered -= parts.Chats.Overlays.Observe;
        Window.FrameRendered -= ui.ScheduleGlass;
        if (OperatingSystem.IsLinux()) WindowPresentation.PresentDirectly(Window) = null;
        frameRecovery?.Dispose();
        frameRecovery = null;
        WindowPresentation.HoldFrame(Window) = null;
        WindowPresentation.FramePresented(Window) -= parts.Track.TrackWindowFramePresented;
        if (OperatingSystem.IsWindows())
        {
            WindowPresentation.TextSource(null) = null;
            WindowPresentation.ClipCovered(null) = null;
            WindowPresentation.YieldDispatcher(null) = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Window.Loaded -= Loaded;
        Window.Closed -= ui.Close;
        Window.Closing -= Closing;
        Window.NativeMessage -= ObserveDisplayChange;
        Window.DpiChanged -= DpiChanged;
        Window.ClientSizeChanged -= Resized;
        Window.DragEnter -= parts.Chats.Composer.RejectOutsideDrop;
        Window.DragOver -= parts.Chats.Composer.RejectOutsideDrop;
        Window.Drop -= parts.Chats.Composer.RejectOutsideDrop;
        Window.Deactivated -= Deactivated;
        Window.Activated -= Activated;
        Window.WindowStateChanged -= StateChanged;
        pageRefresh.Tick -= RefreshPage;
        pageRefresh.Dispose();
        displayRefresh.Dispose();
        Input.Dispose();
#if WINDOWS
        cadence.Dispose();
        textMeasurements.Dispose();
#endif
        DetachPresentation();
    }
}
