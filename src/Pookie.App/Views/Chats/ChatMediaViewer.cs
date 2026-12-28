using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;
using Pookie.App.Messages;
using Aprillz.MewUI.Animation;

namespace Pookie.App;

internal delegate Button ViewerButton(FrameworkElement content, Action action, ObservableValue<bool>? active = null);
internal sealed record ChatViewerBindings(Func<Window> Window, Func<bool> InChats, Func<IEnumerable<ChatMessage>> Timeline,
    Func<string, int, Task> SaveAsync, ViewerButton Button, Func<Slider> Slider, List<HoverReveal> Hovers);

/// <summary>Displays chat videos, images and artwork on a shared surface and retires replaced decoders</summary>
internal sealed class ChatMediaViewer(ChatPlaybackContext media, ChatVoiceController voice,
    ArtworkContextMenu artworkMenu, ChatViewerBindings ui) : IDisposable
{
    internal AnimatedContextMenu ArtworkMenu = null!;
    internal ArtworkMenuImage? PreviewArtwork;
    // A new foreground decoder waits only for the previous viewer close; the
    // account cleanup owner separately retains every older close/start operation.
    internal Task Closing = Task.CompletedTask;
    internal readonly ObservableValue<bool> Open = new(false);
    private readonly DispatcherTimer Timer = new(TimeSpan.FromMilliseconds(33));
    internal ChatVideoSession? Session;
    internal WriteableBitmap? Bitmap;
    internal long Version, Generation;
    internal Image Image = null!, PlayIcon = null!, MuteIcon = null!;
    internal TextBlock Title = null!, Status = null!, Time = null!;
    private Slider Seek = null!;
    private bool Updating, Muted;
    private DateTimeOffset Started;
    internal ChatVideoSurface Surface = null!;
    internal Border Controls = null!;
    private Grid Header = null!;
    internal Button Previous = null!, Next = null!, CloseButton = null!;
    internal (string Id, int Index)? Current;
    internal bool ShowingImage;
    private UIElement? ReturnFocus;
    private bool ReturnFocusKeyboard;
    private long chatImagePreviewRequest;
    private readonly SemaphoreSlim chatImagePreviewGate = new(1, 1);

    private List<(string Id, int Index)> ChatViewerEntries() => ui.Timeline().SelectMany(item =>
        (media.Attachments.Cache.Find(item)?.Attachments ?? []).Select((file, index) => (file, index))
            .Where(pair => !pair.file.AsFile && (pair.file.MediaType.StartsWith("video/", StringComparison.Ordinal) ||
                pair.file.MediaType.StartsWith("image/", StringComparison.Ordinal)))
            .Select(pair => (item.Id, pair.index))).ToList();
    internal async Task NavigateAsync(int direction)
    {
        var entries = ChatViewerEntries(); var index = Current is { } current ? entries.IndexOf(current) : -1;
        if (index >= 0 && index + direction >= 0 && index + direction < entries.Count)
        { var entry = entries[index + direction]; await ActivateAsync(entry.Id, entry.Index); }
    }

    internal void RevealControls()
    {
        Interaction = DateTimeOffset.UtcNow;
        Controls.Opacity = Previous.Opacity = Next.Opacity = 1;
    }

    internal FrameworkElement CreateView()
    {
        Title = new TextBlock().FontSize(16).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        Image = new Image().StretchMode(Stretch.Uniform);
        ArtworkMenu = artworkMenu.Attach(Image, () => ShowingImage ? PreviewArtwork : null,
            point => PictureBounds().Contains(point));
        Status = new TextBlock().FontSize(14).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).Center();
        BuildChatVideoControls();
        CloseButton = TrackButtons.Icon(Icons.View("x", 22, Color.White), () => Close(), TrackButtons.Glass, 40).Right();
        ((MaterialTrackButton)CloseButton).UseLightGlassFinish();
        Header = new Grid().Columns("*,40").Rows("40").Children(Title.CenterVertical(), CloseButton.Column(1));
        Previous = ui.Button(Icons.View("arrow-left", 24, Color.White), () => media.Session.Run(() => NavigateAsync(-1))).Width(40).Height(40).Left().CenterVertical();
        Next = ui.Button(Icons.View("arrow-right", 24, Color.White), () => media.Session.Run(() => NavigateAsync(1))).Width(40).Height(40).Right().CenterVertical();
        foreach (var arrow in new[] { Previous, Next })
        {
            arrow.Transitions = [Transition.Create(UIElement.OpacityProperty, 180)];
            arrow.MouseEnter += _ => RevealControls();
            arrow.MouseMove += _ => RevealControls();
        }
        Layout = new ChatVideoLayout(Image, Status, Header, Controls,
            Previous, Next, SpeedMenu, Gear).Initialize();
        Timer.Tick += RefreshChatVideo;
        Surface = new ChatVideoSurface(Layout).Initialize();
        ((MaterialTrackButton)CloseButton).UseOverlayBackdrop(Surface, Surface.RenderGlassBackdrop);
        Surface.MouseDown += e =>
        {
            if (e.Button != MouseButton.Left || e.Handled) return;
            var local = e.GetPosition(Surface);
            var point = new Point(local.X + Surface.Bounds.X, local.Y + Surface.Bounds.Y);
            if (Controls.IsVisible && Controls.Bounds.Contains(point) || Header.IsHitTestVisible && CloseButton.Bounds.Contains(point) ||
                Previous.IsVisible && Previous.Bounds.Contains(point) || Next.IsVisible && Next.Bounds.Contains(point) ||
                SpeedOpen && SpeedMenu.Bounds.Contains(point)) return;
            e.Handled = true;
            if (PictureBounds().Contains(point))
            { if (Session is { } session) media.Session.Run(session.ToggleAsync); RevealControls(); }
            else Close();
        };
        return Surface;
    }

    internal Rect PictureBounds()
    {
        var size = Image.Source switch
        {
            ImageSource source => new Size(source.PixelWidth, source.PixelHeight),
            WriteableBitmap bitmap => new Size(bitmap.PixelWidth, bitmap.PixelHeight),
            _ => default
        };
        if (size.Width <= 0 || size.Height <= 0) return default;
        var b = Image.Bounds; var scale = Math.Min(b.Width / size.Width, b.Height / size.Height);
        var width = size.Width * scale; var height = size.Height * scale;
        return new Rect(b.X + (b.Width - width) / 2, b.Y + (b.Height - height) / 2, width, height);
    }

    internal async Task ActivateAsync(string messageId, int index)
    {
        var revision = media.Session.Revision();
        var message = ui.Timeline().FirstOrDefault(m => m.Id == messageId); var peer = media.Session.Peer();
        if (message == null || peer == null) return;
        if (media.Attachments.Cache.Find(message) == null && !await media.Attachments.EnsureAsync(message, peer.Value)) return;
        if (media.Session.Disposed() || media.Closing() || !ui.InChats() || media.Session.Revision() != revision || media.Session.Peer() != peer ||
            media.Attachments.Cache.Find(message) is not { } package || index < 0 || index >= package.Attachments.Length) return;
        var file = package.Attachments[index];
        if (!file.AsFile && file.MediaType.StartsWith("video/", StringComparison.Ordinal))
        {
            await OpenVideoAsync(file, messageId, index);
        }
        else if (!file.AsFile && file.MediaType.StartsWith("image/", StringComparison.Ordinal))
            await media.Resources.Track(OpenChatImageAsync(file, messageId, index));
        else if (file.Voice != null) await voice.ActivateMessageAsync(messageId, index);
        else await ui.SaveAsync(messageId, index);
    }

    private async Task OpenChatImageAsync(ChatAttachment file, string messageId, int index)
    {
        var revision = media.Session.Revision(); var request = ++chatImagePreviewRequest;
        var token = media.Session.ReadToken();
        ImageSource? source;
        await chatImagePreviewGate.WaitAsync(token);
        try
        {
            if (request != chatImagePreviewRequest) return;
            // Cache retirement can clear the package during an account change.
            // Decode our own bytes, and serialize full-resolution decodes.
            var encoded = file.Data.ToArray();
            try { source = await Task.Run(() => ChatImagePreview.Decode(encoded, 8192, 8192), token); }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(encoded); }
        }
        finally { chatImagePreviewGate.Release(); }
        if (media.Session.Disposed() || media.Closing() || token.IsCancellationRequested || media.Session.Revision() != revision ||
            request != chatImagePreviewRequest || !ui.InChats()) return;
        if (source == null) { media.Status.Value = UiText.Get("media.image.openFailed"); return; }
        var row = media.Rows().FirstOrDefault(row => row.Bound && row.Message?.Id == messageId);
        UIElement? trigger = index >= 0 && row != null && index < row.Attachments.Children.Count
            ? row.Attachments.Children[index].FindVisualChild<ChatPhotoFrame>() as ChatPhotoFrame : null;
        // The thumbnail may have been recycled while the original was decoded.
        OpenArtwork(source, file.Name, trigger ?? media.Input());
        Current = (messageId, index);
        RefreshChatViewerNavigation();
    }

    private void RefreshChatViewerNavigation()
    {
        var entries = ChatViewerEntries(); var selected = Current is { } current ? entries.IndexOf(current) : -1;
        Previous.IsVisible = selected > 0;
        Next.IsVisible = selected >= 0 && selected < entries.Count - 1;
    }

    internal Task OpenVideoAsync(ChatAttachment file, string messageId, int index) =>
        media.Resources.Track(OpenChatVideoCoreAsync(file, messageId, index));

    private async Task OpenChatVideoCoreAsync(ChatAttachment file, string messageId, int index)
    {
        if (media.Session.Disposed() || media.Closing()) return;
        await voice.PauseForVideoAsync();
        var message = ui.Timeline().FirstOrDefault(item => item.Id == messageId);
        var row = media.Rows().FirstOrDefault(item => item.Message?.Id == messageId);
        ChatVideoFrame? inline = null;
        if (row != null && index >= 0 && index < row.Attachments.Children.Count)
            VisualTree.Visit(row.Attachments.Children[index], child => { if (child is ChatVideoFrame frame) inline = frame; });
        var poster = inline?.FreezeFrame();
        poster ??= message == null ? null : media.Attachments.Cache.SummaryFor(message, media.Session.Peer() ?? 0)?.Photos?.ElementAtOrDefault(index)?.Source;
        if (poster == null && file.Video is { Valid: true } info) poster = ImageSource.FromBgraPixels(info.ThumbWidth, info.ThumbHeight, info.Pixels);
        var replacingVideo = Open.Value;
        Close(true, replacing: true);
        var previousClosing = Closing;
        ShowingImage = false; ReturnFocus = null;
        Layout.ImageMode = false; Controls.IsVisible = SpeedMenu.IsVisible = true;
        if (!replacingVideo) SetExpanded(false, immediate: true);
        RevealControls(); var generation = Generation;
        Image.Source = poster;
        Current = (messageId, index);
        RefreshChatViewerNavigation();
        Time.Text = "0:00"; Remaining.Text = "−0:00"; Seek.Value = 0; SetMuted(false);
        Title.Text = file.Name; Status.Text = ""; Open.Value = true;
        _ = Surface.SetOpen(true);
        Surface.InvalidateMeasure(); ui.Window().PerformLayout();
        VisualTree.Visit(Surface, child => { if (child is FrameworkElement element) element.InvalidateVisual(); });
        ui.Window().InvalidateVisual(); CloseButton.Focus();
        var fadingMusic = media.SuspendMusic();
        try
        {
            await Task.WhenAll(previousClosing, fadingMusic);
            if (media.Session.Disposed() || generation != Generation || !Open.Value) return;
            using var startup = media.Resources.Start(file.Data, Environment.GetEnvironmentVariable("POOKIE_VIDEO_SILENT") == "1");
            await startup.Ready;
            if (media.Session.Disposed() || media.Closing() || generation != Generation || !Open.Value || !startup.TryTake(out var session)) return;
            Session = session; session.Volume((int)Math.Round(Volume.Value)); SetMuted(Volume.Value == 0); session.Rate(Rate); Started = DateTimeOffset.UtcNow; Timer.Start();
        }
        catch (OperationCanceledException) when (media.Session.Disposed() || media.Closing() || generation != Generation) { }
        catch (Exception error)
        {
            ChatVideoRuntime.LogFailure(error);
            if (!media.Session.Disposed() && generation == Generation)
                Status.Text = UiText.Get("chats.video.decodeFailed");
        }
    }

    private void RefreshChatVideo()
    {
        if (!Open.Value || Session is not { } session) return;
        if (session.CopyFrame(ref Bitmap, ref Version))
        { Image.Source = Bitmap; Image.InvalidateVisual(); Status.Text = ""; }
        RefreshControlVisibility();
        var state = session.Snapshot();
        if (state.Failed || Version == 0 && (state.Ended || DateTimeOffset.UtcNow - Started > TimeSpan.FromSeconds(15)))
        { session.LogPlaybackFailure(); Status.Text = UiText.Get("chats.video.saveInstead"); Timer.Stop(); }
        PlayIcon.Source = Icons.Source(state.Playing ? "pause-solid" : "play-solid", Color.White);
        Time.Text = ChatVideoFrame.VideoTime(state.Ended ? state.Length : state.Time); Remaining.Text = "−" + ChatVideoFrame.VideoTime(state.Ended ? 0 : Math.Max(0, state.Length - state.Time));
        Updating = true;
        try { Seek.Value = state.Ended ? 1 : state.Length > 0 ? (double)Math.Max(0, state.Time) / state.Length : 0; }
        finally { Updating = false; }
    }

    internal void Close(bool immediate = false, bool replacing = false)
    {
        ++chatImagePreviewRequest;
        var wasOpen = Open.Value;
        var wasImage = ShowingImage;
        var returnFocus = ReturnFocus;
        var returnFocusKeyboard = ReturnFocusKeyboard;
        ArtworkMenu?.Close(true); PreviewArtwork = null;
        ShowingImage = false; ReturnFocus = null; ReturnFocusKeyboard = false;
        var generation = ++Generation; Timer.Stop(); Open.Value = false; Current = null;
        var session = Session; Session = null;
        var bitmap = Bitmap; Bitmap = null; Version = 0;
        ResetChatVideoControls(keepExpansion: replacing);
        // Replacing the decoder must not hide/reset the presentation surface.
        // Reopening during a close continues the current fade in the other direction.
        var hiding = replacing ? Task.CompletedTask : Surface?.SetOpen(false, immediate || media.Session.Disposed() || !wasOpen) ?? Task.CompletedTask;
        var releasing = session == null ? Task.CompletedTask : media.Resources.ReleaseAsync(session);
        if (media.Session.Disposed() && !wasImage) media.RestoreMusic();
        // The pixel buffer owns managed, lock-protected memory; native GPU image
        // views remain owned by the UI Image/renderer. Once the surface is hidden
        // (or replaced), retire the old pixels/decoder without a dispatcher pump.
        async Task Retire()
        {
            await hiding.ConfigureAwait(false);
            bitmap?.Dispose();
            await releasing.ConfigureAwait(false);
        }
        var retirement = Retire();
        media.Resources.Retain(retirement);
        async Task FinishPresentation()
        {
            await hiding;
            if (generation == Generation && Image != null) Image.Source = null;
            await retirement;
            if (!replacing && generation == Generation && !media.Session.Disposed() && !media.Closing() && !wasImage) media.RestoreMusic();
        }
        var finishing = FinishPresentation();
        Closing = finishing;
        _ = media.Resources.Track(finishing);
        media.Session.Run(() => finishing);
        if (wasOpen && !media.Session.Disposed() && !replacing)
        {
            ui.Window().InvalidateVisual();
            if (wasImage && returnFocus != null) KeyboardFocusFeedback.Restore(returnFocus, returnFocusKeyboard);
            else if (media.Input().IsEnabled) media.Input().Focus();
        }
    }

    internal readonly ObservableValue<bool> Expanded = new(false);
    internal readonly AnimationClock ExpansionClock = new(TimeSpan.FromMilliseconds(300), Easing.CubicBezier(.2, 0, 0, 1));
    private readonly AnimationClock SpeedClock = new(TimeSpan.FromMilliseconds(150), Easing.CubicBezier(.2, 0, 0, 1));
    internal ChatVideoLayout Layout = null!;
    internal Slider Volume = null!, SpeedSlider = null!;
    private TextBlock SpeedValue = null!;
    private bool SyncSpeed;
    internal TextBlock Remaining = null!;
    internal Button Gear = null!;
    internal ShadowDecorator SpeedMenu = null!;
    internal sealed record ChatVideoRateChoice(Button Button, TextBlock Rate, TextBlock Label, TextBlock Check);
    internal readonly Dictionary<double, ChatVideoRateChoice> RateChoices = [];
    private double LastVolume = 100;
    internal double Expansion, ExpansionFrom, SpeedReveal, SpeedFrom, Rate = 1;
    internal bool SpeedOpen;
    internal DateTimeOffset Interaction;

    internal void SetExpanded(bool expanded, bool immediate = false)
    {
        Expanded.Value = expanded; ExpansionFrom = Expansion;
        ExpansionClock.Stop();
        void Apply(double value)
        {
            Expansion = value; Layout.Expansion = value; Surface.Expansion = value;
            Header.Opacity = 1 - value; Header.IsHitTestVisible = value < .5;
            Surface.InvalidateVisual();
        }
        if (immediate) Apply(expanded ? 1 : 0);
        else
        {
            ExpansionClock.TickCallback = t => Apply(ExpansionFrom + ((Expanded.Value ? 1 : 0) - ExpansionFrom) * t);
            ExpansionClock.Start();
        }
        RevealControls();
    }

    internal void SetSpeedMenu(bool open)
    {
        if (!Open.Value && open) return;
        SpeedOpen = open; SpeedFrom = SpeedReveal; SpeedClock.Stop();
        SpeedMenu.IsHitTestVisible = open;
        SpeedClock.TickCallback = t =>
        {
            SpeedReveal = SpeedFrom + ((SpeedOpen ? 1 : 0) - SpeedFrom) * t;
            SpeedMenu.Opacity = SpeedReveal;
        };
        SpeedClock.Start(); RevealControls();
    }

    internal void SetRate(double rate, bool closeMenu = true)
    {
        rate = Math.Round(Math.Clamp(rate, .25, 2) * 20) / 20;
        if (Session is { } session && !session.Rate(rate)) return;
        Rate = rate; SpeedValue.Text = rate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";
        SyncSpeed = true;
        try { SpeedSlider.Value = rate; }
        finally { SyncSpeed = false; }
        foreach (var pair in RateChoices)
        {
            var selected = Math.Abs(pair.Key - rate) < .001;
            pair.Value.Rate.Foreground = pair.Value.Label.Foreground = selected ? ChatBubbleRow.ChatAccent : TrackButtons.OnSurface;
            pair.Value.Check.Opacity = selected ? 1 : 0;
        }
        if (closeMenu) SetSpeedMenu(false);
    }

    internal void SetMuted(bool muted)
    {
        if (!muted && Volume.Value == 0) Volume.Value = LastVolume;
        Muted = muted; Session?.Mute(muted);
        MuteIcon.Source = Icons.Source(muted ? "speaker-slash" : "speaker-high", Color.White);
    }

    private void BuildChatVideoControls()
    {
        PlayIcon = Icons.View("pause-solid", 24, Color.White);
        MuteIcon = Icons.View("speaker-high", 18, Color.White);
        Time = new TextBlock().Text("0:00").FontSize(11).Foreground(TrackButtons.OnSurface).CenterVertical();
        Remaining = new TextBlock().Text("−0:00").FontSize(11).Foreground(TrackButtons.OnSurface).Right().CenterVertical();
        Volume = ui.Slider().Minimum(0).Maximum(100).Value(100).Width(72).CenterVertical();
        Volume.ValueChanged += value => { if (value > 0) LastVolume = value; Session?.Volume((int)Math.Round(value)); SetMuted(value == 0); RevealControls(); };
        Seek = ui.Slider().Minimum(0).Maximum(1).CenterVertical();
        Seek.ValueChanged += value => { if (!Updating) { Session?.Seek(value); RevealControls(); } };
        Gear = ui.Button(Icons.View("gear", 18, Color.White),
            () => SetSpeedMenu(!SpeedOpen)).Width(32).Height(32);
        var top = new Grid().Columns("*,40,*").Rows("40").Margin(-7, 0, -7, 0).Children(
            new StackPanel().Horizontal().Spacing(4).Left().CenterVertical().Children(
                ui.Button(MuteIcon, () => { SetMuted(!Muted); RevealControls(); }).Width(32).Height(32), Volume),
            ui.Button(PlayIcon, () => { if (Session is { } session) media.Session.Run(session.ToggleAsync); RevealControls(); }).Width(40).Height(40).Column(1),
            new StackPanel().Horizontal().Spacing(4).Right().CenterVertical().Column(2).Children(
                ui.Button(Icons.View("arrows-out", 22, Color.White), () => SetExpanded(!Expanded.Value), Expanded).Width(32).Height(32), Gear));
        var timeline = new Grid().Columns("42,*,48").Rows("20").Spacing(6).Children(Time, Seek.Column(1), Remaining.Column(2));
        Controls = new Border().Background(Color.FromArgb(235, 8, 8, 8)).BorderThickness(0).CornerRadius(12).Padding(12, 6)
            .Child(new Grid().Columns("*").Rows("40,20").Spacing(2).Children(top, timeline.Row(1)));
        Controls.Transitions = [Transition.Create(UIElement.OpacityProperty, 180, Easing.CubicBezier(.2, 0, 0, 1))];
        Controls.MouseEnter += _ => RevealControls();
        Controls.MouseMove += _ => RevealControls();
        SpeedValue = new TextBlock().Text("1×").FontSize(12).SemiBold().CenterVertical();
        SpeedSlider = ui.Slider().Minimum(.25).Maximum(2).Value(1).CenterVertical();
        SpeedSlider.ValueChanged += value => { if (!SyncSpeed) SetRate(value, closeMenu: false); };
        var speedHeader = new Grid().Columns("38,*").Rows("32").Spacing(6).Margin(8, 0).Children(SpeedValue, SpeedSlider.Column(1));
        var choices = new StackPanel().Vertical().Spacing(2).Children(speedHeader,
            new Border().Height(1).Background(Color.FromRgb(63, 63, 66)).BorderThickness(0).Margin(0, 4));
        foreach (var (rate, title) in new[] { (.5, UiText.Get("speed.slow")), (1d, UiText.Get("settings.choice.default")), (1.25, UiText.Get("speed.faster")),
            (1.5, UiText.Get("speed.fast")), (1.75, UiText.Get("speed.veryFast")), (2d, UiText.Get("speed.fastest")) })
        {
            var selected = rate == Rate;
            var rateText = new TextBlock().Text(rate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×").FontSize(10).SemiBold().CenterVertical();
            var label = new TextBlock().Text(title).FontSize(13).CenterVertical();
            rateText.Foreground = label.Foreground = selected ? ChatBubbleRow.ChatAccent : TrackButtons.OnSurface;
            var check = new TextBlock().Text("✓").FontSize(14).Foreground(ChatBubbleRow.ChatAccent).CenterVertical(); check.Opacity = selected ? 1 : 0;
            var content = new Grid().Columns("34,*,18").Rows("34").Spacing(6).Children(rateText, label.Column(1), check.Column(2));
            var choice = TrackButtons.Action(content, () => SetRate(rate), TrackButtons.Text, 34).CornerRadius(6).Padding(8, 0);
            content.HorizontalAlignment = HorizontalAlignment.Stretch;
            RateChoices[rate] = new(choice, rateText, label, check); choices.Add(choice);
        }
        SpeedMenu = new ShadowDecorator().BlurRadius(12).OffsetY(3).ShadowColor(Color.FromArgb(90, 0, 0, 0)).CornerRadius(12)
            .Child(new Border().Background(Color.FromRgb(43, 43, 43)).CornerRadius(12).BorderThickness(0).Padding(6).Width(232).Child(choices));
        SpeedMenu.Opacity = 0; SpeedMenu.IsHitTestVisible = false;
        ui.Hovers.Add(new HoverReveal(Gear, SetSpeedMenu, () => SpeedMenu.IsMouseOver || SpeedSlider.IsMouseCaptured));
        ui.Hovers.Add(new HoverReveal(SpeedMenu, SetSpeedMenu, () => Gear.IsMouseOver || SpeedSlider.IsMouseCaptured));
    }

    internal void RefreshControlVisibility()
    {
        if (Expanded.Value && DateTimeOffset.UtcNow - Interaction > TimeSpan.FromMilliseconds(1400) &&
            !Controls.IsMouseOver && !Previous.IsMouseOver && !Next.IsMouseOver && !SpeedOpen && !Seek.IsMouseCaptured && !Volume.IsMouseCaptured)
            Controls.Opacity = Previous.Opacity = Next.Opacity = 0;
    }

    private void ResetChatVideoControls(bool keepExpansion = false)
    {
        if (!keepExpansion) ExpansionClock.Stop();
        SpeedClock.Stop();
        SpeedOpen = false; SpeedReveal = 0;
        SpeedMenu.Opacity = 0; SpeedMenu.IsHitTestVisible = false;
    }

    internal void OpenArtwork(ImageSource source, string title, UIElement returnFocus, Uri? link = null)
    {
        var keyboard = returnFocus is Control control && KeyboardFocusFeedback.IsVisible(control);
        var replacingVideo = Open.Value && !ShowingImage;
        Close(true, replacing: true);
        if (replacingVideo) media.RestoreMusic();
        ShowingImage = true; ReturnFocus = returnFocus;
        PreviewArtwork = new(source, title, link);
        ReturnFocusKeyboard = keyboard;
        // The hidden video speed menu also measures its own text buttons.
        Layout.ImageMode = true; Controls.IsVisible = SpeedMenu.IsVisible = false;
        Previous.IsVisible = Next.IsVisible = false;
        SetExpanded(false, immediate: true);
        Image.Source = source;
        Title.Text = title; Status.Text = "";
        Open.Value = true;
        _ = Surface.SetOpen(true);
        Surface.InvalidateMeasure(); ui.Window().PerformLayout();
        ui.Window().InvalidateVisual(); CloseButton.Focus();
    }

    internal Task CloseForVoiceAsync()
    {
        Close(immediate: true);
        return Closing;
    }

    internal bool HandleImageKey(Key key)
    {
        if (!Open.Value || !ShowingImage) return false;
        if (key == Key.Escape) Close();
        else if (key == Key.Tab) CloseButton.Focus();
        else return false;
        return true;
    }

    internal bool HandleKey(Key key)
    {
        if (!Open.Value) return false;
        switch (key)
        {
            case Key.Escape:
                if (Expanded.Value) SetExpanded(false);
                else Close();
                return true;
            case Key.Left:
            case Key.Right:
                media.Session.Run(() => NavigateAsync(key == Key.Left ? -1 : 1));
                return true;
            case Key.Space:
                if (Session is { } video) media.Session.Run(video.ToggleAsync);
                RevealControls();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Stops frame updates and control animations</summary>
    public void Dispose()
    {
        Timer.Dispose();
        ExpansionClock.Stop();
        SpeedClock.Stop();
    }
}
