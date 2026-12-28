using Pookie.App.Storage;
using System.Numerics;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.Lyrics;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record LyricsPanelBindings(Func<Window> Window, Func<ExpandedPlayerController> Player,
    Func<AppConfiguration> Settings, Func<bool> Disposed, Func<bool> AudioReady, Func<bool> Playing,
    Func<SoundCloudTrack, Task<float[]?>> Waveform, Action<double> Seek,
    Dictionary<ScrollViewer, SmoothScroll> Scrolls, ObservableValue<string> Status,
    Action<string, Action> OpenExternal, Action<Func<Task>> Run, CancellationToken Lifetime);

/// <summary>Owns lyric lookup, row recycling, time synchronization and follow mode for the expanded player</summary>
internal sealed class LyricsPanelController : IDisposable
{
    private bool Visible => ui.Player() is { IsOpen: true, Mode: PlayerPanel.Lyrics };
    private readonly HttpClient Http;
    internal LyricsService Service = null!;
    internal CancellationTokenSource? Request;
    internal LyricsIdentity? Identity;
    internal LyricsResult Result = new(LyricsStatus.Loading);
    private LyricsDisplayRow[] DisplayRows = [];
    private bool CanCheckTiming;
    private SoundCloudTrack? Track;
    private string? ResolvedFingerprint;
    private long Generation;
    private double Position;
    internal int ActiveLine = -1;
    private Button? FollowButton;
    private bool DotsPlaying;
    internal bool Follow = true, Playing;
    internal double FontSize = 40, Spacer;
    internal double? FollowTarget;
    private readonly DispatcherTimer FollowTimer;
    private static readonly TimeSpan LyricsFollowDelay = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan NearbyLyricsFollowDelay = TimeSpan.FromSeconds(2.5);
    internal readonly PaginationItems Items = new(LoadingRowStyle.Compact, item => ((LyricsDisplayRow)item).Index);
    internal sealed record LyricsDisplayRow(int Index, string Text, double Spacer = 0);
    internal static readonly Matrix3x2 ActiveLyricScale = Matrix3x2.CreateScale(1.06f);
    private static readonly Transition[] LyricScaleTransition =
        [Transition.Create(TransformDecorator.TransformProperty, 220, Easing.CubicBezier(.23, 1, .32, 1))];
    private static readonly Transition[] LyricInkTransition =
        [Transition.Create(Control.ForegroundProperty, 220, Easing.CubicBezier(.2, 0, 0, 1))];
    internal sealed class LyricsRowVisual(Grid root, TextBlock text, TransformDecorator zoom, LyricsWaveDots dots)
    {
        internal Grid Root = root;
        internal TextBlock Text = text;
        internal TransformDecorator Zoom = zoom;
        internal bool Emphasized;
        internal LyricsWaveDots Dots = dots;
        internal Button? Credit;
        internal string? CreditProvider;
        internal LyricsDisplayRow? Row;
        internal bool Hovered, Pressed;
        internal byte? TargetAlpha;
    }

    internal readonly Dictionary<Button, LyricsRowVisual> Rows = [];
    internal ItemsControl ListView = null!;
    internal ScrollViewer Scroll = null!;
    private QueueEdgeFade Fade = null!;
    internal LyricsSkeleton Skeleton = null!;
    internal TextBlock Message = null!;
    internal LyricsLayer Content = null!;
    // Text, dots and the empty-state message don't overlap. Fade their ink
    // directly instead of compositing a panel-sized texture over each video frame.
    internal sealed class LyricsLayer : Grid
    {
        internal double Strength { get; private set; }
        /// <inheritdoc/>
        protected override double ChildAlpha => Strength;

        internal void SetStrength(double amount)
        {
            if (Strength == amount) return;
            Strength = amount;
            Opacity = amount == 0 ? 0 : 1;
            InvalidateVisual();
        }
    }
    private bool WasLoading = true;
    internal readonly AnimationClock Reveal = new(TimeSpan.FromMilliseconds(360), Easing.CubicBezier(.2, 0, 0, 1));

    private readonly LyricsPanelBindings ui;

    internal LyricsPanelController(AppDataPaths paths, LrcRedSearch search, LyricsPanelBindings bindings)
    {
        ui = bindings;
        Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        Service = new(new LrclibClient(Http), Path.Combine(paths.Cache, "Lyrics"), search.FindLyricsAsync)
            { Waveforms = new(paths) };
        FollowTimer = new(NearbyLyricsFollowDelay);
        FollowTimer.Tick += CheckLyricsFollowDelay;
    }

    internal FrameworkElement Build()
    {
        // Estimate a single line and its vertical padding until MewUI has
        // actual measurements. Wrapped lines retain their natural height.
        ListView = new ItemsControl { PookieEstimatedRowHeight = 36 + FontSize * 1.25 }
            .ItemsLayout(new RowsLayout()).Background(Color.Transparent)
            .BorderThickness(0).Padding(0).ItemPadding(new Thickness(0));
        ListView.ItemsSource = Items.View;
        ListView.ItemTemplate = new DelegateTemplate<LyricsDisplayRow>(context =>
        {
            var text = new TextBlock().FontSize(FontSize).Bold().Foreground(Color.White)
                .TextAlignment(TextAlignment.Center).TextWrapping(TextWrapping.Wrap);
            text.LineSpacing = 6;
            var dots = new LyricsWaveDots().Foreground(Color.White).Width(90).Height(60).CenterHorizontal().CenterVertical();
            // Scale around the line center without remeasuring wrapped lines or moving the scroll anchor.
            var zoom = new TransformDecorator { Child = text };
            var content = new Grid().Columns("*").Rows("*").Children(zoom, dots);
            Button button = null!;
            button = new Button().Background(Color.Transparent).BorderThickness(0).Padding(12, 18).Content(content)
                .OnClick(() => { if (Rows[button].Row is { Index: >= 0 } row) SeekLine(row.Index); })
                .OnMouseEnter(_ => { Rows[button].Hovered = true; RefreshRow(Rows[button]); })
                .OnMouseLeave(_ => { Rows[button].Hovered = Rows[button].Pressed = false; RefreshRow(Rows[button]); });
            button.MouseDown += args => { if (args.Button == MouseButton.Left) { Rows[button].Pressed = true; RefreshRow(Rows[button]); } };
            button.MouseUp += _ => { Rows[button].Pressed = false; RefreshRow(Rows[button]); };
            var root = new Grid().Columns("*").Rows("Auto").Children(button);
            Rows[button] = new(root, text, zoom, dots);
            context.Register("button", button);
            return root;
        }, (_, row, _, context) =>
        {
            var button = context.Get<Button>("button"); var view = Rows[button];
            view.Hovered = button.IsMouseOver; view.Pressed = false; view.Row = row;
            var branded = row.Index == -3 && row.Text is LrclibClient.Name or LrcRedSearch.Name;
            if (branded && view.CreditProvider != row.Text) SetLyricsCredit(view, row.Text);
            if (view.Credit is { } credit) credit.IsVisible = branded;
            button.IsVisible = !branded;
            view.Text.FontSize = row.Index == -3 ? 13 : FontSize;
            view.Text.FontWeight = row.Index == -3 ? FontWeight.Normal : FontWeight.Bold;
            view.Text.Text = row.Index == -3 ? UiText.Compose($"{UiText.Get("lyrics.creditPrefix")}{row.Text}") : row.Text;
            var gap = row.Index >= 0 && row.Text.Length == 0 && Result.Status == LyricsStatus.Synced;
            view.Text.IsVisible = !gap; view.Dots.IsVisible = gap;
            // Reserve horizontal room for the enlarged glyphs even while this line is inactive.
            view.Zoom.Margin = row.Index >= 0 && Result.Status == LyricsStatus.Synced
                ? new Thickness(12, 0) : default;
            button.Height = row.Spacer > 0 ? row.Spacer : double.NaN;
            button.IsHitTestVisible = button.Focusable = row.Index >= 0 && Result.Status == LyricsStatus.Synced;
            view.Root.IsHitTestVisible = branded || button.IsHitTestVisible;
            button.Cursor = button.IsHitTestVisible ? CursorType.Hand : null;
            // Reveal at the final opacity. Rows recycled during playback still
            // animate their ink when a seek jumps to a new line or instrumental gap.
            if (WasLoading || Reveal.IsRunning) view.Text.Transitions = view.Dots.Transitions = null;
            RefreshRow(view);
            view.Text.Transitions = view.Dots.Transitions = LyricInkTransition;
        }, (_, _, _, context) =>
        {
            var button = context.Get<Button>("button"); var view = Rows[button];
            button.IsHitTestVisible = button.Focusable = false;
            view.Root.IsHitTestVisible = false;
            if (view.Credit is { } credit) credit.IsVisible = false;
            view.Row = null; view.Hovered = view.Pressed = false; view.Dots.Reset();
        });
        Scroll = (ScrollViewer)ListView.FindVisualChild<ScrollViewer>()!;
        ((IVisualTreeHost)Scroll).VisitChildren(element =>
        { if (element is ScrollBar bar) { bar.Opacity = 0; bar.IsHitTestVisible = false; } return true; });
        ui.Scrolls[Scroll] = new SmoothScroll(Scroll)
        {
            RestoringAnchor = () =>
            {
                // During manual scrolling of plain lyrics, a measured row can
                // shift the offset without moving the text on screen.
                if (Result.Status == LyricsStatus.Plain) return true;
                if (!Follow || !ui.Settings().LyricsAutoScroll || Result.Status != LyricsStatus.Synced) return false;
                // Measuring a wrapped line can shift the virtualized viewport mid-scroll.
                // Preserve momentum and recheck the active row against the corrected layout.
                FollowTarget = null;
                return true;
            }
        };
        Scroll.MouseWheel += args => { if (args.Delta.Y != 0) PauseFollowing(); };
        Scroll.KeyDown += args =>
        {
            if (args.Key is not (Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)) return;
            ui.Scrolls[Scroll].Stop();
            PauseFollowing();
        };
        Fade = new(ui.Player().Backdrop) { IsHitTestVisible = false };
        Skeleton = new LyricsSkeleton { FontSize = FontSize };
        Message = new TextBlock().Text(UiText.Get("lyrics.empty.track")).FontSize(40).Bold()
            .Foreground(Color.White).TextAlignment(TextAlignment.Center).TextWrapping(TextWrapping.Wrap)
            .CenterVertical().CenterHorizontal().Margin(12, 0);
        Message.LineSpacing = 6;
        Content = new LyricsLayer { Opacity = 0 };
        Content.Columns("*").Rows("*").Children(ListView, Fade, Message);
        Reveal.TickCallback = amount => { Content.SetStrength(amount); Skeleton.SetStrength(1 - amount); };
        Reveal.CompletedCallback = () => { Skeleton.IsVisible = false; Skeleton.SetActive(false); };
        return new Grid().Columns("*").Rows("*").Children(Content, Skeleton);
    }

    private void SetLyricsCredit(LyricsRowVisual view, string provider)
    {
        if (view.Credit is { } previous)
        {
            view.Root.Remove(previous);
            previous.Dispose();
        }
        var url = provider == LrcRedSearch.Name ? LrcRedSearch.Source : LrclibClient.Source;
        var mark = provider == LrcRedSearch.Name ? (FrameworkElement)LrcRedProviderMark() :
            new Image().Source(ImageSource.FromResource<LyricsPanelController>("Pookie.App.Assets.Branding.lrclib.png"))
                .Width(18).Height(18).StretchMode(Stretch.Uniform);
        var credit = LyricsProviderCredit(UiText.Get("lyrics.credit"), provider, mark,
            () => ui.OpenExternal(url, () => ui.Status.Value = UiText.Compose($"{UiText.Get("links.website.openFailedPrefix")}{provider}"))).CenterHorizontal();
        view.CreditProvider = provider;
        view.Credit = credit;
        view.Root.Add(credit);
    }

    internal static Border LrcRedProviderMark() => new Border().Width(8).Height(8).Background(Color.FromRgb(227, 6, 19));

    internal static Button LyricsProviderCredit(string label, string provider, FrameworkElement mark, Action open) =>
        TrackButtons.Action(new StackPanel().Horizontal().Spacing(6).Children(
                new TextBlock().Text(label).FontSize(12).Foreground(TextAppearance.Secondary).CenterVertical(),
                new StackPanel().Horizontal().Spacing(4).CenterVertical().Children(mark.CenterVertical(),
                    new TextBlock().Text(provider).FontSize(12).Bold().Foreground(TrackButtons.OnSurface).CenterVertical())),
            open, TrackButtons.Text, 26).Hint(UiText.Compose($"{UiText.Get("links.openPrefix")}{provider}"));

    internal void BeginTrack(SoundCloudTrack track)
    {
        CancelRequest(); Generation++;
        Track = track; Identity = TrackLyrics.Identify(track); ResolvedFingerprint = null;
        Result = new(ui.Settings().LyricsEnabled ? LyricsStatus.Loading : LyricsStatus.NotFound); Position = 0; ActiveLine = -1; Playing = false;
        ResumeFollowing(); Render();
        if (Visible) Load();
    }

    internal void RefreshMetadata(SoundCloudTrack track)
    {
        var updated = TrackLyrics.Identify(track);
        if (Identity is not { } previous || previous.Fingerprint != updated.Fingerprint ||
            previous.Isrc != updated.Isrc && Result.Status is not (LyricsStatus.Synced or LyricsStatus.Instrumental))
            BeginTrack(track);
        else
        {
            var waveformChanged = Track?.WaveformUrl != track.WaveformUrl;
            Track = track; Identity = updated;
            if (waveformChanged && (Request != null || Result.Status == LyricsStatus.Plain || CanCheckTiming))
            {
                ResolvedFingerprint = null;
                if (Visible) Load();
            }
        }
    }

    internal void SetActive(bool active)
    {
        Skeleton.SetActive(active && Result.Status == LyricsStatus.Loading);
        if (active && Identity != null && ResolvedFingerprint != Identity.Fingerprint) Load();
        if (!active) { CancelRequest(); FollowTimer.Stop(); ui.Scrolls[Scroll].Stop(); }
        else ResumeFollowing();
        foreach (var row in Rows.Values) RefreshRow(row);
    }

    private void Load()
    {
        if (!ui.Settings().LyricsEnabled || Identity == null || !Visible) return;
        CancelRequest();
        var request = Request = CancellationTokenSource.CreateLinkedTokenSource(ui.Lifetime);
        var token = request.Token;
        var identity = Identity; var generation = Generation;
        ResolvedFingerprint = null;
        if (Result.Status != LyricsStatus.Loading)
        {
            Result = new(LyricsStatus.Loading);
            Render();
        }
        var service = Service;
        var track = Track;
        var waveform = ui.Waveform;
        ui.Run(async () =>
        {
            try
            {
                var (result, canCheck, rows) = await Task.Run(
                    () => PrepareLyricsAsync(service, identity, track, waveform, token), token);
                if (!Current()) return;
                CanCheckTiming = canCheck;
                ResolvedFingerprint = result.Status == LyricsStatus.Unavailable ? null : identity.Fingerprint;
                Apply(result, rows);

                bool Current() => !ui.Disposed() && ui.Settings().LyricsEnabled && !token.IsCancellationRequested &&
                    Request == request && Generation == generation;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (Request == request) { Request = null; request.Dispose(); }
            }
        });
    }

    private static async Task<(LyricsResult Result, bool CanCheck, LyricsDisplayRow[] Rows)> PrepareLyricsAsync(
        LyricsService service, LyricsIdentity identity, SoundCloudTrack? track,
        Func<SoundCloudTrack, Task<float[]?>> waveform, CancellationToken token)
    {
        // Debounce on the worker too. A rapid selection cancels this delay
        // without posting an extra continuation to the rendering thread.
        await Task.Delay(450, token).ConfigureAwait(false);
        var raw = await service.ResolveAsync(identity, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var canCheck = LyricsTiming.CanCheck(raw, identity.Duration) || LyricsTiming.NeedsIntroCheck(raw, identity);
        var result = LyricsTiming.InitialDisplay(raw, identity);
        float[]? samples = null;
        if (canCheck && track?.WaveformUrl != null)
        {
            try { samples = await waveform(track).WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false); }
            catch (TimeoutException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        if (canCheck || result.Status != raw.Status)
            result = await service.AlignAsync(raw, identity, samples ?? [], token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (result, canCheck, CreateRows(result));
    }

    private static LyricsDisplayRow[] CreateRows(LyricsResult result)
    {
        if (result.Document is not { } document || result.Status is not (LyricsStatus.Synced or LyricsStatus.Plain)) return [];
        return document.Lines.Length > 0
            ? document.Lines.Select((line, index) => new LyricsDisplayRow(index, line.Text)).ToArray()
            : document.PlainText.Replace("\r", "").Split('\n').Select((line, index) => new LyricsDisplayRow(index, line)).ToArray();
    }

    internal void CancelRequest()
    {
        if (Request is not { } request) return;
        // Reject stale replies immediately. Let the thread pool unwind the
        // provider and HTTP callbacks instead of blocking the next selection.
        Request = null;
        ui.Run(async () =>
        {
            using (request) await request.CancelAsync().ConfigureAwait(false);
        });
    }

    internal void Apply(LyricsResult result, LyricsDisplayRow[]? rows = null)
    {
        DisplayRows = rows ?? CreateRows(result);
        Result = result; ActiveLine = result.Document?.ActiveLine(Position) ?? -1;
        Render(resetScroll: true);
    }

    private int preparedLinePixels;

    // Prime the recycle pool and first layout while the player is hidden.
    // A resize can change the raster size even when the DPI stays the same.
    internal void PrepareViewport(bool initialize = false)
    {
        if (!initialize && preparedLinePixels == 0) return;
        if (!ui.Settings().LyricsEnabled || Track != null || Items.DataCount != 0) return;
        var player = ui.Player();
        var panel = player.Panel;
        if (panel.Content != null || player.IsOpen || panel.ActualWidth <= 0 || panel.ActualHeight <= 0) return;
        var bounds = new Rect(0, 0, Math.Min(620, panel.ActualWidth), Math.Min(720, panel.ActualHeight));
        var window = ui.Window();
        var pixels = (int)Math.Round(FontForWidth(bounds.Width) * window.DpiScale);
        if (preparedLinePixels == pixels) return;
        var visible = ListView.IsVisible;
        var fadeVisible = Fade.IsVisible;
        var previousResult = Result;
        var previousLine = ActiveLine;
        try
        {
            panel.Content = player.LyricsContent;
            Skeleton.FontSize = FontSize = FontForWidth(bounds.Width);
            Result = new(LyricsStatus.Synced);
            ActiveLine = 0;
            ListView.IsVisible = Fade.IsVisible = true;
            string[] glyphs = ["Aa Аа", "abcde абвгд", "", "0123456789 /,.-?!"];
            var sample = new LyricsDisplayRow[12];
            for (var i = 0; i < sample.Length; i++) sample[i] = new(i, glyphs[i % glyphs.Length]);
            PublishRows(sample, "");
            ListView.ScrollIntoView(0);
            ListView.Measure(bounds.Size);
            ListView.Arrange(bounds);
            Fade.Measure(bounds.Size);
            Fade.Arrange(bounds);
            using var snapshot = new DialogSnapshot(window.GraphicsFactory, bounds, window.DpiScale);
            snapshot.Capture(context =>
            {
                ListView.Render(context);
                Fade.Render(context);
            }, Color.Transparent);
            preparedLinePixels = pixels;
        }
        finally
        {
            Result = previousResult;
            ActiveLine = previousLine;
            Items.SetData([]);
            Scroll.SetScrollOffsets(0, 0);
            ListView.IsVisible = visible;
            Fade.IsVisible = fadeVisible;
            panel.Content = null;
        }
    }

    private void PublishRows(LyricsDisplayRow[] rows, string provider)
    {
        Items.SetData([new LyricsDisplayRow(-1, "", Spacer), .. rows, new LyricsDisplayRow(-4, "", 24),
            new LyricsDisplayRow(-3, provider), new LyricsDisplayRow(-2, "", Math.Max(120, Content.ActualHeight * .55))]);
    }

    private void Render(bool resetScroll = false)
    {
        if (ListView == null) return;
        FollowTarget = null;
        var document = Result.Document;
        Message.Text = ui.Settings().LyricsEnabled ? UiText.Get("lyrics.empty.track") : UiText.Get("lyrics.disabled");
        var hasText = Result.Status is LyricsStatus.Synced or LyricsStatus.Plain;
        var loading = Result.Status == LyricsStatus.Loading;
        resetScroll |= !hasText;
        if (resetScroll) ui.Scrolls[Scroll].Stop();
        ListView.IsVisible = Fade.IsVisible = hasText;
        Message.IsVisible = !hasText && !loading;
        if (hasText && document != null)
        {
            PublishRows(DisplayRows, document.Source);
        }
        else
        {
            DisplayRows = [];
            CanCheckTiming = false;
            if (Items.DataCount != 0) Items.SetData([]);
        }
        if (resetScroll)
        {
            // Inserting into an empty virtual list can shift its anchor to the
            // end. Reset after publishing the new rows and replace any old seek.
            Scroll.SetScrollOffsets(0, 0);
            if (hasText) ListView.ScrollIntoView(0);
        }
        foreach (var view in Rows.Values) RefreshRow(view);
        if (loading)
        {
            Reveal.Stop(); Content.SetStrength(0);
            Skeleton.SetStrength(1); Skeleton.IsVisible = true;
        }
        else if (WasLoading) Reveal.Start();
        WasLoading = loading;
        Skeleton.SetActive(Visible && loading);
    }

    private void RefreshRow(LyricsRowVisual view, bool animateScale = false)
    {
        if (view.Row is not { } row || view.Credit?.IsVisible == true) { view.Dots.Reset(); return; }
        var active = Result.Status == LyricsStatus.Synced && row.Index >= 0 &&
            row.Index == ActiveLine && row.Text.Length > 0;
        if (view.Emphasized != active)
        {
            // Recycled rows bind at their final scale. Only a timestamp change animates.
            view.Emphasized = active;
            view.Zoom.Transitions = animateScale && !ui.Player().Layout.ReduceMotion ? LyricScaleTransition : null;
            view.Zoom.Transform = active ? ActiveLyricScale : Matrix3x2.Identity;
        }
        var opacity = row.Index == -3 ? .5 : row.Index < 0 ? 0 : view.Pressed ? .75 :
            view.Hovered || row.Index == ActiveLine ? 1 : Result.Status == LyricsStatus.Plain ? .85 :
            Math.Abs(row.Index - ActiveLine) == 1 ? .48 : .23;
        var alpha = (byte)Math.Round(opacity * 255);
        if (view.TargetAlpha != alpha)
        {
            view.TargetAlpha = alpha;
            view.Text.Foreground = view.Dots.Foreground = Color.FromArgb(alpha, 255, 255, 255);
        }
        view.Dots.SetActive(view.Dots.IsVisible && row.Index == ActiveLine && Visible &&
            Playing && ui.Playing());
    }

    internal void Tick(double position, bool? playing = null)
    {
        Position = position;
        if (playing.HasValue) Playing = playing.Value;
        var previous = ActiveLine;
        ActiveLine = Result.Document?.ActiveLine(position) ?? -1;
        var animateDots = Playing && ui.Playing();
        var playbackChanged = DotsPlaying != animateDots;
        DotsPlaying = animateDots;
        if (!Visible ||
            previous == ActiveLine && !playbackChanged) return;
        foreach (var view in Rows.Values)
        {
            if (view.Row is not { Index: >= 0 } row) continue;
            if (previous == ActiveLine ? row.Index == ActiveLine :
                Math.Abs(row.Index - previous) <= 1 || Math.Abs(row.Index - ActiveLine) <= 1)
                RefreshRow(view, animateScale: true);
        }
    }

    private static double FontForWidth(double width) => Math.Clamp(width / 15, 28, 42);

    internal void UpdateFrame()
    {
        if (!Visible || Content.ActualHeight <= 0) return;
        // The list is hidden during lookup. Use its already arranged slot so
        // the first batch of rows is measured with the final font and insets.
        var font = FontForWidth(Content.ActualWidth);
        var spacer = Math.Max(80, Content.ActualHeight * .35);
        if (Math.Abs(font - FontSize) > .5 || Math.Abs(spacer - Spacer) > 1)
        {
            FontSize = font; Spacer = spacer; Message.FontSize = Skeleton.FontSize = font;
            if (!ListView.IsVisible) return;
            Render();
            foreach (var view in Rows.Values) if (view.Row?.Index != -3) { view.Text.FontSize = font; view.Text.InvalidateMeasure(); }
            ListView.InvalidateMeasure(); return;
        }
        if (Scroll.ActualHeight <= 0 || !ui.Settings().LyricsAutoScroll || !Follow || Result.Status != LyricsStatus.Synced) return;
        var index = Math.Max(0, ActiveLine);
        if (FollowButton == null || Rows[FollowButton].Row?.Index != index)
        {
            FollowButton = null;
            foreach (var (button, view) in Rows)
                if (view.Row?.Index == index) { FollowButton = button; break; }
        }
        var selected = FollowButton;
        var scroll = ui.Scrolls[Scroll];
        if (selected == null)
        {
            scroll.Stop();
            FollowTarget = null;
            ListView.ScrollIntoView(index + 1);
            return;
        }
        var scale = ui.Window().DpiScale;
        // Row bounds already include the presenter's pixel-snapped scroll offset.
        // Adding the fractional offset back makes the target move as the spring advances.
        var renderedOffset = LayoutRounding.RoundToPixel(Scroll.VerticalOffset, scale);
        var position = renderedOffset + (selected.Bounds.Y - Scroll.Bounds.Y) + selected.ActualHeight / 2 - Scroll.ActualHeight * .4;
        position = Math.Clamp(LayoutRounding.RoundToPixel(position, scale), 0, SmoothScroll.Maximum(Scroll));
        if (FollowTarget is { } previous && Math.Abs(previous - position) * scale < 1.5 &&
            (scroll.IsRunning || Math.Abs(Scroll.VerticalOffset - position) * scale < 1.5)) return;
        FollowTarget = position;
        scroll.ScrollTo(position);
    }

    internal void PauseFollowing()
    {
        if (!ui.Settings().LyricsAutoScroll || Result.Status != LyricsStatus.Synced) return;
        Follow = false;
        FollowTarget = null;
        FollowTimer.Stop();
        FollowTimer.Interval = NearbyLyricsFollowDelay;
        FollowTimer.Start();
    }

    private void CheckLyricsFollowDelay()
    {
        // Check the arranged viewport after the wheel motion has had time to settle.
        if (FollowTimer.Interval == NearbyLyricsFollowDelay && !IsActiveLyricVisible())
        {
            FollowTimer.Interval = LyricsFollowDelay - NearbyLyricsFollowDelay;
            return;
        }
        ResumeFollowing();
    }

    private bool IsActiveLyricVisible()
    {
        if (ActiveLine < 0) return false;
        foreach (var (button, view) in Rows)
        {
            if (view.Row?.Index != ActiveLine) continue;
            var ink = view.Dots.IsVisible ? view.Dots.Bounds : view.Text.Bounds;
            var visible = Scroll.Bounds.Intersect(ink);
            // A recycled viewport can retain the focused row at its old bounds.
            // Hit testing excludes such rows, even if their bounds still overlap.
            if (!visible.IsEmpty && Scroll.HitTest(visible.Center) is { } hit &&
                (ReferenceEquals(hit, button) || button.IsAncestorOf(hit))) return true;
        }
        return false;
    }

    internal void ResumeFollowing()
    {
        FollowTimer.Stop(); Follow = ui.Settings().LyricsEnabled && ui.Settings().LyricsAutoScroll;
        FollowTarget = null;
        // Paused playback can leave the render loop idle when the timer expires.
        // Request the frame that starts centering, even with no moving controls.
        if (Visible) ui.Window().InvalidateVisual();
    }

    private void SeekLine(int index)
    {
        if (!ui.AudioReady() || Result.Status != LyricsStatus.Synced || Result.Document is not { } document || index < 0 || index >= document.Lines.Length) return;
        ResumeFollowing();
        ui.Seek(document.Lines[index].Start);
    }

    internal void ApplyPreferences(AppConfiguration before)
    {
        if (before.LyricsEnabled != ui.Settings().LyricsEnabled)
        {
            CancelRequest(); ++Generation;
            ResolvedFingerprint = null;
            Result = new(ui.Settings().LyricsEnabled ? LyricsStatus.Loading : LyricsStatus.NotFound);
            Render();
            if (ui.Settings().LyricsEnabled && Visible) Load();
        }
        if (before.LyricsAutoScroll != ui.Settings().LyricsAutoScroll || before.LyricsEnabled != ui.Settings().LyricsEnabled)
        {
            FollowTimer.Stop();
            if (ui.Settings().LyricsEnabled && ui.Settings().LyricsAutoScroll) ResumeFollowing();
            else { Follow = false; ui.Scrolls[Scroll].Stop(); }
        }
    }

    /// <summary>Cancels pending lookups and releases the timer, animation and provider resources</summary>
    public void Dispose()
    {
        CancelRequest(); FollowTimer.Dispose();
        Reveal.Stop();
        Skeleton.SetActive(false); Fade.Dispose();
        foreach (var row in Rows.Values) row.Dots.Reset();
        Service.Dispose(); Http.Dispose();
    }
}
