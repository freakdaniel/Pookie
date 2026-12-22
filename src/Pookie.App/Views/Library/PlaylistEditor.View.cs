using System.Globalization;
using Aprillz.MewUI.Rendering;
using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class PlaylistEditor
{
    internal TextBox Permalink = null!, Genre = null!, Tags = null!, Date = null!,
        Buy = null!, Label = null!;
    internal PlaylistEditorChoice ReleaseType = null!, License = null!;
    internal Image Artwork = null!;
    internal Button ArtworkButton = null!, CloseButton = null!;
    internal Border Focus = null!;
    internal Border Cover = null!;
    internal TrackArtworkOverlay ArtworkOverlay = null!;
    internal FadingAction SaveReveal = null!;
    internal PlaylistAddressField PermalinkGlass = null!;
    private (double Width, double Scale) PreparedAccess;
    internal DialogPageDeck Pages = null!;
    internal PlaylistEditorFrame Frame = null!;
    internal FrameworkElement Tabs = null!;
    internal FrameworkElement Footer = null!;
    internal FrameworkElement[] PageContents = [];
    internal readonly ObservableValue<int> Tab = new(0);
    internal StackPanel TrackRows = null!;
    internal TextBlock TrackSummary = null!;
    internal TextBlock Validation = null!;
    internal readonly List<SoundCloudTrack> Tracks = [];
    private long TrackArtworkGeneration;
    internal bool OrderComplete, LoadingFields, ChoosingArtwork;
    private byte[]? ArtworkBytes;
    private ImageSource? StagedArtwork;
    internal string OriginalPermalink = "", OriginalDate = "", OriginalType = "";

    private TextBox PlaylistEditInput(string placeholder, int max = 255)
    {
        var field = new TextBox().Placeholder(placeholder).MaxLength(max).Height(28).FontSize(14)
            .Background(Color.Transparent).BorderThickness(0).Padding(0);
        field.OnTextChanged(_ => { if (!LoadingFields) Refresh(); });
        return field;
    }

    private static Grid PlaylistEditRow(string label, FrameworkElement input, bool multiline = false, bool compact = false) =>
        new Grid().Columns(compact ? "80,*" : "124,*").Spacing(12).MinHeight(28).Margin(16, 8).Children(
            new TextBlock().Text(label).FontSize(14).Foreground(TrackButtons.OnSurface)
                .VerticalAlignment(multiline ? VerticalAlignment.Top : VerticalAlignment.Center).Margin(0, multiline ? 4 : 0, 0, 0),
            input.Column(1).VerticalAlignment(multiline ? VerticalAlignment.Top : VerticalAlignment.Center));

    private static Border PlaylistEditGroup(params FrameworkElement[] rows)
    {
        var content = new StackPanel().Vertical();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) content.Add(new Border().Height(1).Margin(16, 0).BorderThickness(0).Background(Color.FromArgb(20, 255, 255, 255)));
            content.Add(rows[i]);
        }
        return new Border().CornerRadius(18).BorderThickness(0).Background(Color.FromRgb(41, 41, 45)).Child(content);
    }

    private static StackPanel PlaylistEditSection(string title, params FrameworkElement[] rows) =>
        new StackPanel().Vertical().Spacing(6).Children(
            new TextBlock().Text(title).FontSize(12).Foreground(TextAppearance.Secondary).Margin(16, 0), PlaylistEditGroup(rows));
    internal FrameworkElement CreateView()
    {
        Name = PlaylistEditInput(UiText.Get("playlist.edit.title"));
        Permalink = PlaylistEditInput(""); Genre = PlaylistEditInput(UiText.Get("playlist.edit.genrePlaceholder"));
        Tags = PlaylistEditInput(UiText.Get("playlist.edit.addTags"), 4000); Date = PlaylistEditInput(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern, 20);
        Buy = PlaylistEditInput("https://", 2000); Label = PlaylistEditInput(UiText.Get("playlist.edit.labelName"));
        Description = new MultiLineTextBox().Placeholder(UiText.Get("playlist.edit.descriptionPlaceholder")).MaxLength(4000).Wrap(true).FontSize(14)
            .Background(Color.Transparent).BorderThickness(0).Padding(0, 4, 18, 4).Height(64);
        Description.OnTextChanged(_ => { if (!LoadingFields) Refresh(); });
        Privacy = new PlaylistPrivacySelector(value => { IsPrivate = value; Refresh(); });
        ReleaseType = new PlaylistEditorChoice(UiText.Get("playlist.edit.releaseType"), ("playlist", UiText.Get("common.playlist")), ("album", UiText.Get("common.album")), ("ep", "EP"), ("single", UiText.Get("playlist.releaseType.single")), ("compilation", UiText.Get("playlist.releaseType.compilation")))
        {
            Changed = Refresh
        };
        License = new PlaylistEditorChoice(UiText.Get("common.license"), ("all-rights-reserved", UiText.Get("license.allRightsReserved")),
            ("cc-by", UiText.Get("license.cc.attribution")), ("cc-by-sa", UiText.Get("license.cc.shareAlike")),
            ("cc-by-nd", UiText.Get("license.cc.noDerivatives")), ("cc-by-nc", UiText.Get("license.cc.nonCommercial")),
            ("cc-by-nc-sa", "CC BY-NC-SA"), ("cc-by-nc-nd", "CC BY-NC-ND"), ("no-rights-reserved", UiText.Get("license.publicDomain")))
        {
            Changed = Refresh
        };
        Artwork = new Image().StretchMode(Stretch.UniformToFill);
        ArtworkOverlay = context.Covers.CreateCoverPlayback(Artwork, () => context.Run(PickPlaylistEditorArtworkAsync),
            size: 44, glyphSize: 22, scrim: Color.FromArgb(100, 0, 0, 0), actionGlyph: "pencil-simple");
        ArtworkButton = ArtworkOverlay.PlaybackButton!.Hint(UiText.Get("playlist.actions.changeArtwork"));
        Cover = new Border().Width(128).Height(128).CornerRadius(18).BorderThickness(0).ClipToBounds().Child(
            context.Covers.ArtworkLayer(Artwork).Children(ArtworkOverlay));
        Cover.MouseEnter += _ => ArtworkOverlay.SetHovered(true);
        Cover.MouseLeave += _ => ArtworkOverlay.SetHovered(false);
        var basic = new StackPanel().Vertical().Margin(24, 0, 24, 24).Children(
            new Grid().Columns("128,*").Spacing(16).Children(Cover.Top(), PlaylistEditGroup(
                PlaylistEditRow(UiText.Get("common.title"), Name, compact: true),
                PlaylistEditRow(UiText.Get("common.description"), Description, multiline: true, compact: true)).Column(1)));
        TrackSummary = new TextBlock().FontSize(13).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        TrackRows = new StackPanel().Vertical().Spacing(6);
        var tracks = new StackPanel().Vertical().Spacing(16).Margin(24, 0, 24, 24).Children(TrackSummary, TrackRows);
        var release = new StackPanel().Vertical().Spacing(12).Margin(24, 0, 24, 24).Children(
            PlaylistEditSection(UiText.Get("playlist.edit.release"), PlaylistEditRow(UiText.Get("playlist.edit.releaseType"), ReleaseType), PlaylistEditRow(UiText.Get("playlist.edit.releaseDate"), Date)),
            PlaylistEditSection(UiText.Get("playlist.edit.categories"), PlaylistEditRow(UiText.Get("common.genre"), Genre), PlaylistEditRow(UiText.Get("playlist.edit.tags"), Tags)),
            PlaylistEditSection(UiText.Get("feed.post.label"), PlaylistEditRow(UiText.Get("playlist.edit.label"), Label), PlaylistEditRow(UiText.Get("playlist.edit.buyLink"), Buy),
                PlaylistEditRow(UiText.Get("common.license"), License)));
        PermalinkGlass = new PlaylistAddressField(Permalink);
        var access = new StackPanel().Vertical().Spacing(12).Margin(24, 0, 24, 24).Children(
            new StackPanel().Vertical().Spacing(8).Children(PermalinkGlass,
                new TextBlock().Text(UiText.Get("playlist.edit.urlHint")).FontSize(12).Foreground(TextAppearance.Secondary).Margin(16, 0)),
            PlaylistEditGroup(PlaylistEditRow(UiText.Get("playlist.edit.visibility"), Privacy)));
        static FrameworkElement Scroll(FrameworkElement child) => new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0, 0, 4, 0).Content(child);
        PageContents = [basic, tracks, release, access];
        Pages = new DialogPageDeck(PlaylistEditorFrame.MotionEasing, Scroll(basic), Scroll(tracks), Scroll(release), Scroll(access));
        Tabs = new StackPanel().Horizontal().Spacing(24).Children(
            SectionTabs.Create(UiText.Get("playlist.edit.basics"), Tab, 0, () => SelectTab(0), animateSelection: false),
            SectionTabs.Create(UiText.Get("common.tracks"), Tab, 1, () => SelectTab(1), animateSelection: false),
            SectionTabs.Create(UiText.Get("playlist.releaseType.release"), Tab, 2, () => SelectTab(2), animateSelection: false),
            SectionTabs.Create(UiText.Get("common.access"), Tab, 3, () => SelectTab(3), animateSelection: false));
        Message = new TextBlock().FontSize(12).Foreground(TextAppearance.Secondary).TextWrapping(TextWrapping.Wrap).MaxHeight(44).IsVisible(false);
        Validation = new TextBlock().FontSize(12).Foreground(TrackButtons.OnSelected).TextWrapping(TextWrapping.Wrap).MaxHeight(44).IsVisible(false);
        SaveButton = TrackButtons.Icon(Icons.View("check", 26, Color.White), () => context.Run(SaveAsync), TrackButtons.Glass, 44)
            .Hint(UiText.Get("playlist.edit.saveChanges")).IsVisible(false);
        ((MaterialTrackButton)SaveButton).GlassAccent(Color.FromArgb(235, 0, 155, 245), Color.White);
        ((MaterialTrackButton)SaveButton).UseGlassAccentStateLayer();
        SaveReveal = new FadingAction(SaveButton).Width(44).Height(44);
        // Reserve the action's column while hidden so editing never moves the tabs or resizes the card.
        Focus = new Border { Focusable = true, IsTabStop = false }.Background(Color.Transparent).BorderThickness(0)
            .Height(44).Margin(24, 24, 24, 16).Child(new Grid().Columns("*,44").Spacing(12).Children(
                Tabs.CenterVertical(), SaveReveal.Column(1)));
        Footer = new StackPanel().Vertical().Spacing(12).Margin(24, 0, 24, 24).Children(Validation, Message);
        Fields = new StackPanel().Vertical().Children(Pages);
        var content = new DockPanel().LastChildFill().Children(Focus.DockTop(), Footer.DockBottom(),
            Fields);
        var card = new GlassCard { HoverEnabled = false, ResizeInProgress = () => Frame?.Resizing == true }.CornerRadius(24).Padding(0).Child(
            new Border().Background(Color.Transparent).BorderThickness(0).CornerRadius(24).ClipToBounds().Child(content));
        Frame = new PlaylistEditorFrame(card);
        Frame.Initialize();
        CloseButton = TrackButtons.Icon(Icons.View("x", 20), Close, TrackButtons.Glass).Top();
        ((MaterialTrackButton)CloseButton).UseLightGlassFinish();
        Dialog = new ModalDialog(Frame, Focus, CloseButton, staticBackdrop: true, cacheTransition: true,
            backdropTint: TrackDialogChrome.MatteTint, glassSurface: card, refreshTransition: () => Pages.Animating || Frame.Resizing,
            glassMaximumHeight: PlaylistEditorFrame.MaximumHeight, transitionMaximumHeight: PlaylistEditorFrame.MaximumHeight)
        {
            DismissRequested = Close,
            Closed = () => { Frame.Freeze(); SaveReveal.Show(false, animate: false); ArtworkOverlay.Reset(); ClearPlaylistEditArtwork(); }
        };
        return Dialog;
    }

    internal void SelectTab(int tab)
    {
        ArtworkOverlay.SetHovered(false);
        ReleaseType.CloseMenu(); License.CloseMenu();
        Tab.Value = tab; Pages.Show(tab); Fit(); Focus.Focus();
    }

    private void PreparePlaylistEditAccess()
    {
        var width = Math.Max(1, Math.Min(PlaylistEditorFrame.PreferredWidth, context.Window().ClientSize.Width - 32) - 52);
        var scale = context.Window().DpiScale;
        if (PreparedAccess == (width, scale)) return;
        // Prime the small glass rims before the modal starts animating. Hidden
        // pages otherwise pay their first raster/upload cost in a tab transition.
        var graphics = Application.Current.GraphicsFactory;
        using var rendering = graphics.AcquireBackgroundRenderScope();
        using var surface = graphics.CreateSurface(RenderSurfaceDescriptor.CpuPixels(
            (int)Math.Ceiling(width * scale), (int)Math.Ceiling(48 * scale), scale, debugName: "PlaylistFieldPreparation"));
        using var renderContext = graphics.CreateContext(surface);
        renderContext.BeginFrame(surface);
        try
        {
            renderContext.Clear(Color.Transparent);
            PermalinkGlass.Measure(new(width, 44));
            PermalinkGlass.Arrange(new(0, 0, width, 44));
            PermalinkGlass.Render(renderContext);
            Privacy.Measure(new(Math.Max(0, width - 168), 48));
            Privacy.Arrange(new(0, 0, Math.Max(0, width - 168), 48));
            Privacy.Render(renderContext);
        }
        finally { renderContext.EndFrame(); }
        PreparedAccess = (width, scale);
    }

    internal void Fit(bool animate = true)
    {
        if (Frame == null || LoadingFields || Target == null) return;
        Footer.IsVisible = Validation.IsVisible || Message.IsVisible;
        var width = Math.Min(PlaylistEditorFrame.PreferredWidth, Math.Max(0, context.Window().ClientSize.Width - 32));
        Focus.Measure(new(width, double.PositiveInfinity));
        Footer.Measure(new(width, double.PositiveInfinity));
        var chrome = Focus.DesiredSize.Height + Footer.DesiredSize.Height;
        var selected = PageContents[Tab.Value];
        selected.Measure(new(Math.Max(0, width - 4), double.PositiveInfinity));
        var pageHeight = Math.Min(selected.DesiredSize.Height,
            Math.Max(0, Math.Min(PlaylistEditorFrame.MaximumHeight, context.Window().ClientSize.Height - 32) - chrome));
        Pages.SetPageHeight(Tab.Value, pageHeight);
        Frame.Fit(chrome + pageHeight, animate && Dialog.IsOpen && !Dialog.Running);
    }

    private static string PlaylistEditDateValue(SoundCloudPlaylist playlist)
    {
        if (DateTimeOffset.TryParse(playlist.ReleaseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date.ToString("d", CultureInfo.CurrentCulture);
        if (playlist.ReleaseYear is { } year && playlist.ReleaseMonth is { } month && playlist.ReleaseDay is { } day)
            try { return new DateOnly(year, month, day).ToString("d", CultureInfo.CurrentCulture); } catch (ArgumentOutOfRangeException) { }
        return "";
    }

    private PlaylistMetadataUpdate PlaylistEditMetadata(SoundCloudPlaylist playlist)
    {
        static string? Change(string value, string? original) => value == (original ?? "") ? null : value;
        var date = Date.Text.Trim();
        if (DateOnly.TryParseExact(date, CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed)) date = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new(Change(Permalink.Text.Trim(), OriginalPermalink), Change(Genre.Text.Trim(), playlist.Genre),
            Change(Tags.Text.Trim(), playlist.TagList), Date.Text.Trim() == OriginalDate ? null : date,
            Change(ReleaseType.Value, OriginalType), Change(Buy.Text.Trim(), playlist.PurchaseUrl),
            Change(Label.Text.Trim(), playlist.LabelName), Change(License.Value, playlist.License ?? "all-rights-reserved"));
    }

    private void RenderPlaylistEditTracks()
    {
        var generation = ++TrackArtworkGeneration;
        foreach (var child in TrackRows.Children.ToArray()) { TrackRows.Remove(child); (child as IDisposable)?.Dispose(); }
        TrackSummary.IsVisible = !OrderComplete;
        TrackSummary.Text = OrderComplete ? ""
            : UiText.Get("playlist.edit.partialTrackList");
        for (var i = 0; i < Tracks.Count; i++)
        {
            var index = i; var track = Tracks[i];
            var cover = new Image().Width(44).Height(44).StretchMode(Stretch.UniformToFill);
            var artwork = new Border().Width(44).Height(44).CornerRadius(6).BorderThickness(0).ClipToBounds()
                .Child(context.Covers.ArtworkLayer(cover)).CenterVertical();
            var url = track.ArtworkUrl ?? track.User?.AvatarUrl;
            context.Covers.SetCardArtwork(cover, null, url);
            context.Run(async () =>
            {
                var cached = context.Images.LibraryCoverCache.GetValueOrDefault(track.Id) ?? (url == null ? null : context.Images.CollectionImages.GetValueOrDefault(url));
                var source = await context.Images.CompactArtworkAsync(url, context.Images.CompactArtworkSide(44), cached);
                if (!context.Disposed() && generation == TrackArtworkGeneration && Target != null)
                    context.Covers.SetCardArtwork(cover, source, url, finished: true);
            });
            Button Action(string icon, string hint, int direction, bool available)
            {
                var button = TrackButtons.Icon(Icons.View(icon, 18), () => EditDraftTrack(index, direction), TrackButtons.Text, 36).Hint(hint);
                button.IsEnabled = available && OrderComplete; return button;
            }
            TrackRows.Add(new Grid().Columns("44,*,Auto,Auto").Rows("56").Spacing(12).Children(
                artwork,
                new StackPanel().Vertical().Spacing(3).Column(1).CenterVertical().Children(new TextBlock().Text(track.Title.Length == 0 ? UiText.Get("track.unavailable") : track.Title).FontSize(14).TextTrimming(TextTrimming.CharacterEllipsis),
                    new TextBlock().Text(track.Author).FontSize(12).Foreground(TextAppearance.Secondary).TextTrimming(TextTrimming.CharacterEllipsis)),
                new TextBlock().Text(TrackText.FormatTime(track.DurationSeconds)).FontSize(12).Foreground(TextAppearance.Secondary).Column(2).CenterVertical(),
                new StackPanel().Horizontal().Spacing(2).Column(3).CenterVertical().Children(Action("caret-up", UiText.Get("common.moveUp"), -1, i > 0),
                    Action("caret-down", UiText.Get("common.moveDown"), 1, i < Tracks.Count - 1), Action("x", UiText.Get("playlist.actions.removeFromPlaylist"), 0, true))));
        }
    }

    internal void EditDraftTrack(int index, int direction)
    {
        if (!OrderComplete || Target?.Playlist is not { } playlist || Session is not { } session ||
            edits.IsPending(session, playlist.Id) || index < 0 || index >= Tracks.Count) return;
        if (direction == 0) Tracks.RemoveAt(index);
        else if (index + direction >= 0 && index + direction < Tracks.Count)
            (Tracks[index], Tracks[index + direction]) = (Tracks[index + direction], Tracks[index]);
        RenderPlaylistEditTracks(); Refresh();
    }

    private void ClearPlaylistEditArtwork()
    {
        context.Covers.StopCardArtwork(Artwork); Artwork.Source = null;
        StagedArtwork?.Dispose(); StagedArtwork = null; ArtworkBytes = null;
    }

    private async Task PickPlaylistEditorArtworkAsync()
    {
        if (ChoosingArtwork || Target == null || Session is not { } session) return;
        ChoosingArtwork = true; Refresh(); var target = Target;
        try
        {
            var files = await FileDialog.OpenFilesAsync(new OpenFileDialogOptions { Owner = context.Window(), Title = UiText.Get("playlist.artwork.label"), Multiselect = false,
                Filters = [new FileFilter(UiText.Get("artwork.limit.small"), "*.jpg", "*.jpeg")] }, context.Lifetime);
            if (files is not { Length: > 0 } || !Dialog.IsOpen || Target != target || context.Api.Session != session) return;
            var file = new FileInfo(files[0]);
            if (file.Length > 1048576) throw new ArgumentException(UiText.Get("artwork.validation.smallJpeg"));
            var bytes = await File.ReadAllBytesAsync(file.FullName, context.Lifetime);
            if (!new PlaylistEditRequest("artwork", context.User()?.Id ?? 0, target.Playlist!.Id, Artwork: Convert.ToBase64String(bytes)).IsValid())
                throw new ArgumentException(UiText.Get("artwork.jpeg.readFailed"));
            var image = await Task.Run(() => Storage.ArtworkImage.Prepare(bytes), context.Lifetime);
            if (!Dialog.IsOpen || Target != target || context.Api.Session != session) { image.Dispose(); return; }
            context.Covers.StopCardArtwork(Artwork); Artwork.Source = image; ArtworkOverlay.ArtworkChanged();
            StagedArtwork?.Dispose(); StagedArtwork = image; ArtworkBytes = bytes;
        }
        catch (Exception error) { SetPlaylistEditMessage(context.FriendlyError(error)); }
        finally { ChoosingArtwork = false; Refresh(); }
    }

    private void SetPlaylistEditMessage(string message)
    { Message.Text = message; Message.IsVisible = message.Length > 0; Fit(); }

    private void ValidatePlaylistEdit(PlaylistUpdateRequest? request)
    {
        var invalidAddress = request?.Metadata?.Permalink is { } slug && !new PlaylistMetadataUpdate(Permalink: slug).IsValid();
        PermalinkGlass.SetInvalid(invalidAddress, animate: Dialog.IsOpen && !Dialog.Running);
        Permalink.Hint(invalidAddress ? UiText.Get("playlist.edit.permalinkCharacters") : UiText.Get("playlist.edit.url"));
        var message = "";
        if (request != null && !request.IsValid())
        {
            message = request.Title.Length == 0 ? UiText.Get("playlist.edit.titleRequired") :
                invalidAddress ? "" :
                request.Metadata is { ReleaseDate: { } date } && !new PlaylistMetadataUpdate(ReleaseDate: date).IsValid() ? UiText.Format("playlist.edit.invalidReleaseDate", CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern):
                request.Metadata is { PurchaseUrl: { } url } && !new PlaylistMetadataUpdate(PurchaseUrl: url).IsValid() ? UiText.Get("playlist.edit.purchaseUrlInvalid") :
                UiText.Get("playlist.edit.invalidFields");
        }
        Validation.Text = message; Validation.IsVisible = message.Length > 0;
    }
}
