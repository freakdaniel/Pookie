using Pookie.App.Messages;
using System.Runtime.CompilerServices;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum ShareAccessAction
{
    /// <summary>Keep existing access</summary>
    None,
    /// <summary>Replace the private link token</summary>
    ResetSecret,
    /// <summary>Make the mix public</summary>
    PublishMix,
    /// <summary>Make the mix private</summary>
    HideMix
}

internal sealed record ShareDialogBindings(Action UpdatePageCache, Action<StackPanel> ResetDismissal,
    ConditionalWeakTable<ImageSource, Task<PlayerPalette>> Palettes, Action<string, Action> OpenExternal,
    Func<LibraryItem?, bool> IsSystemCollection);

/// <summary>Owns the share overlay and invalidates outstanding lookups when it closes or changes target</summary>
internal sealed partial class ShareDialog(LibraryDialogContext context, ShareMessageSender delivery,
    ShareDialogBindings ui) : IDisposable
{
    internal ModalDialog Dialog = null!;
    internal PlaylistDialogContent Content = null!;
    internal PaletteGlassCard Preview = null!;
    internal Image Cover = null!;
    internal TextBlock Title = null!, Author = null!, Message = null!;
    internal TextBlock TrackDuration = null!, TrackPlays = null!;
    internal StackPanel TrackStats = null!;
    internal TextBlock Link = null!;
    internal IClipboardService? Clipboard;
    internal Border FocusAnchor = null!;
    internal CopyFeedbackGlyph CopyIcon = null!;
    internal Grid LinkRow = null!;
    internal GlassCard LinkGlass = null!;
    internal Button Copy = null!;
    internal StackPanel Form = null!;
    internal DialogPageDeck Pages = null!;
    internal StackPanel LinksPanel = null!;
    internal FrameworkElement ComposePanel = null!, EmbedPanel = null!;
    internal readonly ObservableValue<int> Tab = new(0);
    internal readonly List<Button> Destinations = [];
    internal LibraryItem? Target;
    internal Uri? LinkUri;
    private CancellationTokenSource? Request;
    private long Generation;
    private bool Closing;
    private bool PreparingClose;
    private bool configuringShare;
    internal Button[] Tabs = [];

    internal void OpenTrack(SoundCloudTrack track) => Open(LibraryItem.FromTrack(track));

    internal Button TrackButton(Func<SoundCloudTrack?> track, string style = TrackButtons.Glass, double size = 44) =>
        TrackButtons.Icon(Icons.View("arrow-square-out", 20), () => { if (track() is { } value) Open(LibraryItem.FromTrack(value)); }, style, size).Hint(UiText.Get("common.share"));

    internal FrameworkElement CreateView()
    {
        Title = new TextBlock().FontSize(15).SemiBold().TextTrimming(TextTrimming.CharacterEllipsis);
        Author = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis);
        Cover = new Image().Width(56).Height(56).StretchMode(Stretch.UniformToFill);
        TrackDuration = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).Right();
        TrackPlays = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).Right();
        TrackStats = new StackPanel().Vertical().Spacing(5).Children(TrackDuration, CompactTrackRow.CreatePlayCountLine(TrackPlays, 12, TextAppearance.MutedIcon));
        Preview = TrackDialogChrome.Preview(context.Covers.ArtworkLayer(Cover), Title, Author, TrackStats);
        Link = new TextBlock().FontSize(13).TextTrimming(TextTrimming.CharacterEllipsis).Height(26)
            .VerticalTextAlignment(TextAlignment.Center).IsHitTestVisible(false);
        MixLinkPlaceholder = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis)
            .VerticalTextAlignment(TextAlignment.Center).Height(26).IsHitTestVisible(false).IsVisible(false);
        CopyIcon = new CopyFeedbackGlyph { Reverted = () => Copy.Hint(UiText.Get("share.link.copy")) };
        Copy = TrackButtons.Icon(CopyIcon, CopyLink, TrackButtons.Glass, 48).Hint(UiText.Get("share.link.copy"));
        ((MaterialTrackButton)Copy).GlassAccent(TrackButtons.BlueGlassAccent, Color.White);
        ((MaterialTrackButton)Copy).UseGlassAccentStateLayer();
        var time = ShareTimeButton();
        LinkGlass = new GlassCard { HoverEnabled = false, ShadowEnabled = false }.CornerRadius(24)
            .Background(GlassSheen.LightControlTint(TrackButtons.GlassSurface)).Padding(0).Child(
                new Grid().Columns("*,Auto").Rows("48").Children(
                    Link.Column(0).CenterVertical().Margin(16, 0, 8, 0), MixLinkPlaceholder.Column(0).CenterVertical().Margin(16, 0, 8, 0),
                    time.Column(1), ShareAccessButton().Column(1)));
        Message = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).MaxHeight(44).IsVisible(false);
        var destinations = new ShareDestinationsRow();
        foreach (var (label, service, icon, color) in new[]
        {
            ("Telegram", "telegram", "SimpleIcons.social-telegram", Color.FromRgb(38, 165, 228)),
            (UiText.Get("share.platform.vk"), "vk", "SimpleIcons.social-vk", Color.FromRgb(0, 119, 255)),
            ("X", "x", "SimpleIcons.social-x", Color.Black),
            ("Snapchat", "snapchat", "snapchat", Color.FromRgb(255, 252, 0)),
            (UiText.Get("share.platform.email"), "email", "envelope", Color.FromRgb(227, 113, 53))
        })
        {
            var foreground = service == "snapchat" ? Color.Black : Color.White;
            var button = TrackButtons.Icon(Icons.View(icon, service == "snapchat" ? 32 : 24, foreground), () => OpenShareDestination(service),
                TrackButtons.Tonal, 56).CenterHorizontal();
            ((MaterialTrackButton)button).Palette(color, foreground);
            destinations.Add(new StackPanel().Vertical().Spacing(8).Children(button,
                new TextBlock().Text(label).FontSize(12).Foreground(TrackButtons.OnSurface).CenterHorizontal()));
            Destinations.Add(button);
        }
        LinksPanel = new StackPanel().Vertical().Spacing(16).Children(
            LinkRow = new Grid().Columns("*,Auto").Rows("48").Spacing(12).Children(
                LinkGlass, Copy.Column(1)), SharePrivateView(), DestinationsPanel = destinations);
        ComposePanel = ShareComposeView().IsVisible(false);
        EmbedPanel = ShareEmbedView().IsVisible(false).Margin(0, 0, 18, 0);
        LinksPanel.Margin(0, 0, 18, 0);
        // These tabs reset while their modal is hidden. Framework property
        // transitions can otherwise retain the previous tab's animated value.
        Tabs = [SectionTabs.Create(UiText.Get("share.tabs.link"), Tab, 0, () => SelectTab(0), animateSelection: false),
            SectionTabs.Create(UiText.Get("share.tabs.message"), Tab, 1, () => SelectTab(1), animateSelection: false),
            SectionTabs.Create(UiText.Get("playlist.edit.widget"), Tab, 2, () => SelectTab(2), animateSelection: false)];
        var tabs = new StackPanel().Horizontal().Spacing(24).Children(Tabs).Margin(0, 0, 18, 0);
        FocusAnchor = new Border { Focusable = true, IsTabStop = false }.Background(Color.Transparent).BorderThickness(0).Child(tabs);
        Pages = new DialogPageDeck(LinksPanel, ComposePanel, EmbedPanel);
        Form = new StackPanel().Vertical().Spacing(16).Margin(24, 24, 6, 24).Children(
            FocusAnchor, Pages, Message.Margin(0, 0, 18, 0));
        var card = TrackDialogChrome.MatteBody(Form, () => Content?.Resizing == true);
        Content = new PlaylistDialogContent(card, Preview);
        var close = TrackButtons.Icon(Icons.View("x", 20), () => Close(), TrackButtons.Glass).Top();
        ((MaterialTrackButton)close).UseLightGlassFinish();
        Dialog = TrackDialogChrome.MatteDialog(Content, card, FocusAnchor, close, () => Pages.Animating, tall: true);
        Dialog.DismissRequested = () => Close();
        // Animate the plaque on the live tree, after the perspective transition.
        // Otherwise its motion recaptures and blurs the whole dialog each frame.
        Dialog.Opened = Content.RevealTrack;
        Dialog.Closed = () =>
        {
            ui.UpdatePageCache();
            if (!Sending) { SendBusyHeld = false; RefreshShareCompose(snap: true); }
            WidgetPreview.Close();
            Closing = false; Content.FreezeSize(); Content.ResetTrack(); Preview.ResetPalette();
            context.Covers.StopCardArtwork(Cover); Cover.Source = null;
        };
        return Dialog;
    }

    internal async Task WarmAsync()
    {
        Content.ShowTrackImmediately();
        try
        {
            // Prime each hidden tab's editors, glyphs and graphics before a
            // user can start a height transition. No recipient lookup is made
            // while the dialog is closed; the iframe is plain editor text.
            foreach (var tab in new[] { 1, 2, 0 })
            {
                SelectTab(tab);
                if (tab == 1) { RecipientEmpty.IsVisible = true; RecipientResults.IsVisible = false; }
                if (tab == 2) EmbedCode.Text = ShareContent.BuildShareEmbed(new("https://soundcloud.com/"), false, false, "#ff5500");
                FitShareContent(); Dialog.InvalidateTransitionSnapshot();
                await Dialog.WarmTransitionAsync(context.Lifetime);
            }
        }
        finally
        {
            RecipientEmpty.IsVisible = false; RecipientResults.IsVisible = true;
            EmbedCode.Text = ""; SelectTab(0); Content.ResetTrack(); Dialog.InvalidateTransitionSnapshot();
        }
        // Cache the normal opening state, with the plaque still hidden.
        await Dialog.WarmTransitionAsync(context.Lifetime);
    }

    internal void Open(LibraryItem item)
    {
        if (item.Track == null && item.Playlist == null) return;
        ui.ResetDismissal(Form);
        ResetShareRequest();
        var generation = Generation;
        var reopening = Dialog.IsOpen;
        if (!Closing) { Content.ResetTrack(); Preview.ResetPalette(); }
        Closing = PreparingClose = false; WidgetPreview.ResumeFromPopup(); Content.IsHitTestVisible = true;
        SendBusyHeld = false;
        Target = item;
        AccessAction = ShareAccessAction.None;
        var mix = ui.IsSystemCollection(item);
        MixShareLoading = mix && !context.Demo;
        PrivateLoading = !mix && !context.Demo && item.Playlist is { Id: > 0, IsPrivate: true };
        LinkUri = PrivateLoading || MixShareLoading ? null : item.Playlist is { } playlist ? PlaylistSharing.ShareUri(playlist) : ShareContent.TrackLink(item.Track?.PermalinkUrl);
        // The setters also refit an already open dialog. Opening only needs
        // one measurement after all panels have been reset for the new item.
        configuringShare = true;
        try
        {
            Title.Text = item.Title; Author.Text = item.Track?.Author ?? item.Playlist?.MadeFor?.Username ?? item.Playlist?.User?.Username ?? item.Subtitle;
            RefreshShareTrackStats();
            StartSeconds = null; UpdateShareTimeLabel(false);
            TimeAction.IsVisible = item.Track != null;
            ResetShareCompose(); ResetShareEmbed(); SelectTab(0, animate: false);
            // Apply mix permissions after resetting the previous dialog's selection.
            RefreshPrivateShare(opening: true);
            RefreshLink();
        }
        finally { configuringShare = false; }
        context.Covers.SetCollectionArtwork(Cover, item);
        Request = CancellationTokenSource.CreateLinkedTokenSource(context.Lifetime);
        var token = Request.Token;
        FitShareContent();
        Dialog.InvalidateTransitionSnapshot();
        Dialog.Show();
        ui.UpdatePageCache();
        if (reopening) Content.RevealTrack();
        context.Run(() => LoadShareArtworkAsync(item, generation, token));
        if (MixShareLoading) context.Run(() => LoadMixSharingAsync(item.Playlist!.Urn, generation, token));
        if (PrivateLoading && item.Playlist is { } privatePlaylist) context.Run(() => ResolveSharePlaylistAsync(privatePlaylist, generation, token));
        if (LinkUri == null && item.Track is { Id: > 0 } track) context.Run(() => ResolveShareTrackAsync(track, generation, token));
    }

    private void ResetShareRequest()
    {
        CopyIcon.Reset();
        ActionsFade.Stop();
        TimePopup?.Close(true, false); AccessPopup?.Close(true, false);
        ++Generation; StopShareSearch(); Request?.Cancel(); Request?.Dispose(); Request = null;
    }

    internal void Close(bool immediate = false)
    {
        if (immediate)
        {
            WidgetColorPopup?.Close(true, false); WidgetPreview?.Deactivate();
            ResetShareRequest(); Target = null; LinkUri = null;
            PreparingClose = false; Dialog?.Close(true); return;
        }
        if (Dialog?.IsOpen != true || Closing) return;
        Closing = PreparingClose = true; Content.FreezeSize(); Content.IsHitTestVisible = false;
        ResetShareRequest(); Target = null; LinkUri = null;
        var generation = Generation;
        context.Run(async () =>
        {
            await WidgetPreview.FreezeForPopupAsync();
            if (context.Disposed() || generation != Generation || !Closing)
            { WidgetPreview.ResumeFromPopup(); return; }
            PreparingClose = false;
            WidgetColorPopup?.Close(); WidgetPreview.Deactivate();
            Content.HideTrack(() => { Closing = false; Dialog.Close(); });
        });
    }

    private async Task ResolveShareTrackAsync(SoundCloudTrack track, long generation, CancellationToken token)
    {
        try
        {
            var resolved = await context.Api.GetTrackAsync(track.Id, token);
            if (context.Disposed() || generation != Generation) return;
            LinkUri = ShareContent.TrackLink(resolved.PermalinkUrl); Target = LibraryItem.FromTrack(resolved); RefreshShareTrackStats(); RefreshLink();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error)
        { if (!context.Disposed() && generation == Generation) SetShareMessage(context.FriendlyError(error)); }
    }

    private async Task LoadShareArtworkAsync(LibraryItem item, long generation, CancellationToken token)
    {
        var image = context.Images.CachedCollectionArtwork(item) ?? await context.Images.FetchImageAsync(item.ArtworkUrl, token, maximumSide: 256);
        if (context.Disposed() || generation != Generation || !Dialog.IsOpen) return;
        context.Covers.SetCardArtwork(Cover, image, item.ArtworkUrl, item.Track != null ? Icons.MissingTrackArtwork : "music-notes", finished: true);
        if (image == null) return;
        var palette = await ui.Palettes.GetValue(image, source => Task.Run(() => PlayerPalette.FromArtwork(source), context.Lifetime));
        var colors = await Task.Run(() => ArtworkSwatches.FromArtwork(image), context.Lifetime);
        if (!context.Disposed() && generation == Generation && Dialog.IsOpen) { Preview.SetPalette(palette); SetWidgetSwatches(colors); }
    }

    internal void RefreshLink()
    {
        Dialog?.InvalidateTransitionSnapshot();
        var link = LinkUri == null ? "" : new UriBuilder(LinkUri) { Fragment = StartSeconds is { } seconds && Target?.Track != null ? "t=" + TrackText.FormatTime(seconds) : "" }.Uri.AbsoluteUri;
        Link.Text = link; CopyIcon.Reset(Dialog?.IsOpen == true); Copy.Hint(UiText.Get("share.link.copy"));
        Copy.IsEnabled = link.Length > 0;
        TimeAction.IsEnabled = Copy.IsEnabled && Target?.Track is { DurationSeconds: > 0 } track && double.IsFinite(track.DurationSeconds);
        foreach (var button in Destinations) button.IsEnabled = Copy.IsEnabled;
        if (Tab.Value != 2)
            SetShareMessage(ui.IsSystemCollection(Target) ? "" :
                PrivateLoading ? UiText.Get("share.link.loadingSecret") : LinkUri == null ?
                Target?.Playlist?.IsPrivate == true ? UiText.Get("share.link.reopenAfterFailure") : UiText.Get("share.item.missingLink") : "");
        RefreshShareCompose(); RefreshShareEmbed();
    }

    private void RefreshShareTrackStats()
    {
        var track = Target?.Track;
        TrackStats.IsVisible = track != null;
        TrackDuration.Text = track == null ? "" : TrackText.FormatTime(track.DurationSeconds);
        TrackPlays.Text = track?.PlaybackCount is { } count ? TrackText.ShortCount(count) : "—";
    }

    internal void CopyLink()
    {
        if (!Copy.IsEnabled || Link.Text.Length == 0) return;
        var clipboard = Clipboard ?? Application.Current.PlatformServices.Clipboard;
        var copied = clipboard?.TrySetText(Link.Text) == true;
        context.Status.Value = copied ? UiText.Get("clipboard.copiedStatus") : UiText.Get("clipboard.copyFailed");
        if (copied) CopyIcon.ShowCopied(); else CopyIcon.Reset(true);
        Copy.Hint(copied ? UiText.Get("clipboard.copied") : UiText.Get("clipboard.copyRetry"));
    }

    private void OpenShareDestination(string service)
    {
        if (!Copy.IsEnabled || Target == null) return;
        if (service == "email")
        {
            var title = Target.Title; var body = Link.Text;
            context.Run(async () =>
            {
                try { await Platform.ExternalBrowser.OpenMailAsync(title, body, context.Lifetime); }
                catch (OperationCanceledException) when (context.Lifetime.IsCancellationRequested) { }
                catch (Exception error) { if (!context.Disposed()) SetShareMessage(UiText.Get("share.email.launchFailed")); Pookie.Logging.AppLog.Failure("Pookie.Share", "Не удалось открыть почту", error); }
            });
            return;
        }
        var link = Uri.EscapeDataString(Link.Text); var text = Uri.EscapeDataString(Target.Title);
        var url = service switch
        {
            "telegram" => $"https://t.me/share/url?url={link}&text={text}",
            "vk" => $"https://vk.com/share.php?url={link}&title={text}",
            "x" => $"https://twitter.com/intent/tweet?url={link}&text={text}",
            "snapchat" => $"https://www.snapchat.com/share?link={link}",
            _ => null
        };
        if (url != null) ui.OpenExternal(url, () => SetShareMessage(UiText.Get("browser.openFailed")));
    }

    internal void SelectTab(int tab, bool animate = true)
    {
        if (ui.IsSystemCollection(Target) && (tab == 2 || tab == 1 && !Tabs[1].IsEnabled)) return;
        TimePopup?.Close(true, false); AccessPopup?.Close(true, false);
        if (tab != 1) StopShareSearch();
        if (tab != 2) WidgetColorPopup?.Close(true, false);
        Tab.Value = tab;
        Pages.Show(tab, animate && Dialog?.IsOpen == true && !Closing);
        if (tab != 2) WidgetPreview.Deactivate();
        SetShareMessage("");
        if (tab == 1) { RefreshShareCompose(); context.Run(SearchRecipientsAsync); }
        if (tab == 2) RefreshShareEmbed();
        FitShareContent();
        if (Dialog?.IsOpen == true && context.Window().FocusManager.FocusedElement is TextBox or MultiLineTextBox)
            FocusAnchor.Focus();
    }

    private void SetShareMessage(string text)
    { Message.Text = text; Message.IsVisible = text.Length > 0; FitShareContent(); }

    private void FitShareContent()
    {
        if (Content == null || Form == null || Closing || configuringShare) return;
        Content.BodyHeightLimit = Tab.Value == 2
            ? Math.Max(PlaylistDialogContent.MaximumBodyHeight, context.Window().ClientSize.Height - 140)
            : PlaylistDialogContent.MaximumBodyHeight;
        if (Tab.Value == 2) FitShareWidgetPreview();
        var width = Content.BodyBounds.Width > 0 ? Content.BodyBounds.Width : PlaylistDialogContent.PreferredWidth;
        var selected = Pages.PageContent(Tab.Value);
        selected.Measure(new(Math.Max(0, width - Form.Margin.Left - Form.Margin.Right), double.PositiveInfinity));
        Pages.SetPageHeight(Tab.Value, selected.DesiredSize.Height);
        Form.Measure(new(width, double.PositiveInfinity));
        // Opening already animates the whole dialog. Settle its initial size
        // before that capture; only tab/content changes resize an open dialog.
        // The deck temporarily retains the taller outgoing page for painting.
        var height = Form.DesiredSize.Height - Pages.DesiredSize.Height + Pages.PageHeight(Tab.Value);
        // Keep painting the outgoing row in its full page viewport while the card
        // moves toward the already-collapsed layout. Detaching it then costs no height.
        if (selected == LinksPanel && !ActionsShown && DestinationsPanel.IsVisible)
            height -= DestinationsPanel.DesiredSize.Height + LinksPanel.Spacing;
        Content.FitCreation(height, animate: Dialog?.IsOpen == true);
    }

    internal bool HandleKey(KeyEventArgs e)
    {
        if (WidgetColorPopup?.IsOpen == true)
        {
            WidgetColorPopup.HandleKey(e);
            return true;
        }
        return HandleShareAccessKey(e) || HandleShareTimeKey(e) || Dialog.HandleKey(e);
    }

    internal Task PrepareTooltipAsync(object target) =>
        ReferenceEquals(target, EmbedCopy) && Dialog?.IsOpen == true && Tab.Value == 2
            ? WidgetPreview.FreezeForTooltipAsync() : Task.CompletedTask;

    internal void ResumeFromTooltip() => WidgetPreview?.ResumeFromTooltip();

    internal Task Shutdown => WidgetPreview?.Shutdown ?? Task.CompletedTask;

    /// <summary>Cancels dialog reads and releases popups, animations and search timer</summary>
    public void Dispose()
    {
        Close(true);
        TimePopup?.Dispose();
        AccessPopup?.Dispose();
        WidgetColorPopup?.Dispose();
        TimeMotion.Stop();
        SearchTimer.Dispose();
    }
}
