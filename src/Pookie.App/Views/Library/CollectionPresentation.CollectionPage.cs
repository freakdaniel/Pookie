using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class CollectionPresentation
{
    internal ItemsControl CollectionTrackList { get; private set; } = null!;

    internal ItemsControl CollectionTrackCards { get; private set; } = null!;

    internal ItemsControl CollectionTrackWaves { get; private set; } = null!;
    internal readonly Dictionary<Grid, (LikedTrackRow Row, int Position)> CollectionWaveRows = [];
    internal readonly Dictionary<Button, (LikedTrackTile Tile, int Position)> CollectionTrackTiles = [];
    private double collectionTrackArtworkSize = 176;

    internal Image CollectionCover { get; private set; } = null!;
    internal Image CollectionBackdrop { get; private set; } = null!;
    internal Image CollectionPlayIcon { get; private set; } = null!;

    internal TextBlock CollectionTitle { get; private set; } = null!;
    internal TextBlock CollectionAuthorLabel { get; private set; } = null!;
    internal TextBlock CollectionMeta { get; private set; } = null!;
    internal TextBlock CollectionDescription { get; private set; } = null!;

    internal Button CollectionPlay { get; private set; } = null!;
    internal Button CollectionShare { get; private set; } = null!;
    internal Button CollectionDescriptionToggle { get; private set; } = null!;

    internal TrackPageColumns CollectionHero { get; private set; } = null!;

    internal Grid CollectionTitleBlock { get; private set; } = null!;
    internal Grid CollectionMetadataLine { get; private set; } = null!;
    internal Grid CollectionTools { get; private set; } = null!;

    internal TextBlock CollectionTags { get; private set; } = null!;
    internal TextBlock CollectionCount { get; private set; } = null!;
    internal TextBlock CollectionCountLabel { get; private set; } = null!;
    internal TextBlock CollectionDuration { get; private set; } = null!;

    internal ExpandedGlassSurface CollectionStats { get; private set; } = null!;
    private Border collectionHeroFrame = null!, collectionScrim = null!;
    private CardShadow collectionHeroShadow = null!;
    private ArtworkGlassSheen collectionSheen = null!;

    internal Button CollectionFollow { get; private set; } = null!;
    internal Button CollectionMore { get; private set; } = null!;
    internal Button CollectionMixQueue { get; private set; } = null!;

    internal TextBox CollectionFilter { get; private set; } = null!;

    internal DebouncedAction CollectionFilterDebounce { get; private set; } = null!;
    private SearchActivityGlyph collectionFilterGlyph = null!;

    internal StackPanel CollectionDescriptionHost { get; private set; } = null!;

    internal ScrollViewer CollectionDescriptionScroll { get; private set; } = null!;

    internal TextBlock CollectionEmpty { get; private set; } = null!;

    internal DispatcherTimer? LibraryHoverTimer { get; private set; }

    private double libraryHoverOffset;
    private long lastLibraryHoverMovement;

    private SoundCloudUser? CollectionAuthor => Ui.LibraryView.State.Displayed?.Playlist?.User;
    internal ItemsControl CollectionTrackView => Ui.LibraryView.State.CollectionMode.Value switch { TrackViewMode.Waveform => CollectionTrackWaves, TrackViewMode.List => CollectionTrackList, _ => CollectionTrackCards };
    internal ScrollViewer? CollectionScroll => (Ui.LibraryView.State.PlaylistVisible.Value ? CollectionTrackView : Ui.Library.CollectionGrid).FindVisualChild<ScrollViewer>() as ScrollViewer;
    private bool LibraryHoverViewsVisible => Ui.Identity.Workspace.IsVisible && (OperatingSystem.IsLinux() && Ui.Navigation.CurrentPage.Value is Page.UserProfile or Page.Home ||
        Ui.Navigation.CurrentPage.Value == Page.LibraryTracks && (Ui.LibraryView.State.LikesMode.Value != TrackViewMode.Waveform || OperatingSystem.IsWindows()) ||
        Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && Ui.LibraryView.State.PlaylistVisible.Value &&
        (Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.List || OperatingSystem.IsLinux() ||
            OperatingSystem.IsWindows() && Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Waveform));
    private bool PlaybackScrollVisible => OperatingSystem.IsLinux() && Ui.Identity.Workspace.IsVisible &&
        !Ui.DialogsView.TrackDialogVisible && !Ui.PlayerControls.Expanded.Host.IsVisible && (Ui.PlaybackState.AudioPreparing || Ui.PlaybackState.AudioReady && !Ui.PlaybackState.Paused);
    internal bool LibraryPointerPaused => Ui.CollectionView.LibraryHoverSuspended || Ui.DialogsView.TrackDialogVisible;

    internal bool UsesCompactHoverPause(CompactTrackRow row) => row.CollectionRow || Ui.Likes.LikedCompactList.IsAncestorOf(row.Root) ||
        OperatingSystem.IsLinux() && (Ui.Profiles.UserOverview.IsAncestorOf(row.Root) || Ui.Home.HomeChartColumns.IsAncestorOf(row.Root));

    internal void ObserveLibraryPointerMotion()
    {
        if (Ui.Runtime.IsDisposed) return;
        var offset = Ui.ShellControls.ShellScroll.VerticalOffset;
        if (offset == libraryHoverOffset) return;
        libraryHoverOffset = offset;
        if (OperatingSystem.IsLinux()) Ui.ShellControls.StartupHeader.InvalidateBackdrop();
        var wasPlaybackViewportMoving = Ui.CollectionView.PlaybackViewportMoving;
        Ui.CollectionView.PlaybackViewportMoving = PlaybackScrollVisible;
        if (!LibraryHoverViewsVisible && !Ui.CollectionView.PlaybackViewportMoving) return;
        lastLibraryHoverMovement = Environment.TickCount64;
        if (Ui.CollectionView.LibraryHoverSuspended)
        {
            if (wasPlaybackViewportMoving != Ui.CollectionView.PlaybackViewportMoving) RefreshLibraryPointerRows();
            return;
        }

        // Scrolling can put several rows per second under a stationary
        // pointer. Their hover animations and glass captures can wait for
        // the row the pointer actually comes to rest on.
        Ui.CollectionView.LibraryHoverSuspended = true;
        if (LibraryHoverTimer == null)
        {
            LibraryHoverTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80));
            LibraryHoverTimer.Tick += ResumeLibraryPointer;
        }
        LibraryHoverTimer.Start();
        RefreshLibraryPointerRows();
    }

    private void ResumeLibraryPointer()
    {
        if ((LibraryHoverViewsVisible || PlaybackScrollVisible) &&
            Environment.TickCount64 - lastLibraryHoverMovement < 90) return;
        Ui.CollectionView.PlaybackViewportMoving = false;
        LibraryHoverTimer?.Stop();
        Ui.CollectionView.LibraryHoverSuspended = false;
        RefreshLibraryPointerRows();
        if (OperatingSystem.IsWindows() && Ui.RowState.LikedRows.Count != 0) Ui.Artwork.ScheduleCardGlass();
        Ui.Artwork.ApplyPendingPlayerPalette();
        if (Ui.Queue.QueuePresentationPending) Ui.Queue.RefreshQueue();
    }

    internal void RefreshLibraryPointerRows()
    {
        foreach (var row in Ui.RowState.CompactTrackRows)
            if ((row.Hovered || row.Trailing.Animating) && UsesCompactHoverPause(row)) Ui.Rows.RefreshCompactTrackRow(row);
        foreach (var tile in Ui.Likes.LikedTiles.Values)
            if (tile.Root.IsMouseOver) tile.RefreshHover();
        if (OperatingSystem.IsLinux())
        {
            var movingCollectionTools = Ui.CollectionView.LibraryHoverSuspended && Ui.Navigation.CurrentPage.Value == Page.LibraryCollection &&
                (Ui.CollectionView.PlaybackViewportMoving ||
                    Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Waveform && LibraryItemRules.IsSystemCollection(Ui.LibraryView.State.Displayed));
            VisualTree.Visit(CollectionTools, element =>
            {
                if (element is GlassToolGroup tool) tool.SetTranslationInProgress(movingCollectionTools);
            });
            foreach (var (tile, _) in CollectionTrackTiles.Values)
                if (tile.Root.IsMouseOver) tile.RefreshHover();
        }
        foreach (var row in Ui.RowState.LikedRows.Values)
            if (row.PauseHoverOnScroll) RefreshWaveRowMotion(row);
    }

    internal FrameworkElement PlaylistCollectionPage()
    {
        CollectionTrackList = CreateCollectionTrackList();
        CollectionTrackCards = CreateCollectionTrackCards();
        CollectionTrackWaves = CreateCollectionTrackWaves();
        Ui.LibraryView.State.CollectionMode.Changed += () => { RefreshCollectionTracks(); CollectionScroll?.SetScrollOffsets(0, 0); };
        CollectionCover = new Image().StretchMode(Stretch.UniformToFill);
        CollectionTags = new TextBlock().FontSize(16).SemiBold().Foreground(Color.FromArgb(184, 255, 255, 255))
            .TextAlignment(TextAlignment.Right).TextWrapping(TextWrapping.Wrap).MaxHeight(44).TextTrimming(TextTrimming.CharacterEllipsis).Right().Top();
        CollectionCount = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(28).Bold().CenterHorizontal();
        CollectionCountLabel = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(11).Bold().CenterHorizontal();
        // The «р» in every count label paints 2 DIPs below its trimmed baseline.
        CollectionDuration = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(13).SemiBold().Opacity(.72).Margin(0, 2, 0, 0).CenterHorizontal();
        CollectionStats = new ExpandedGlassSurface().Width(100).Height(100).CornerRadius(50).Padding(0)
            .Background(TrackButtons.GlassSurface).BorderThickness(0).Right().Bottom().IsHitTestVisible(false)
            .Content(new StackPanel().Vertical().Spacing(6).Center().Children(CollectionCount, CollectionCountLabel, CollectionDuration));
        CollectionBackdrop = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
        CollectionBackdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 240)];
        CollectionTitle = new CommentTextBlock().FontSize(28).Bold().TextWrapping(TextWrapping.Wrap).MaxHeight(70).TextTrimming(TextTrimming.CharacterEllipsis);
        CollectionAuthorLabel = TrackDetailController.DetailSubtitle();
        CollectionMeta = TrackDetailController.DetailSubtitle();
        CollectionDescription = new TextBlock().FontSize(14).FontWeight(FontWeight.Normal).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).MaxHeight(48).TextTrimming(TextTrimming.CharacterEllipsis);
        CollectionPlayIcon = Icons.View("play-solid", 28, TrackButtons.OnSurface).Center();
        CollectionPlay = TrackButtons.Icon(CollectionPlayIcon,
            () => Ui.Runtime.Run(PlayDisplayedCollectionAsync), TrackButtons.Glass, 64);
        Ui.Profiles.AttachUserLink(CollectionAuthorLabel, () => CollectionAuthor);
        CollectionAuthorLabel.Focusable = CollectionAuthorLabel.IsTabStop = true;
        CollectionAuthorLabel.KeyDown += e =>
        {
            if (e.Handled || e.Key is not (Key.Enter or Key.Space) || CollectionAuthor is not { Id: > 0 } user) return;
            e.Handled = true; Ui.Runtime.Run(() => Ui.Profiles.OpenUserProfileAsync(user));
        };
        CollectionDescriptionToggle = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.learnMore")).FontSize(13), () =>
        {
            Ui.LibraryView.State.DescriptionExpanded = !Ui.LibraryView.State.DescriptionExpanded;
            RefreshCollectionDescription();
        }, TrackButtons.Text, 32).Padding(0).Left();
        CollectionMetadataLine = new Grid().Columns("Auto,*").Rows("Auto").Height(21).Spacing(6).Children(
            CollectionAuthorLabel.Column(0).Left().CenterVertical(), CollectionMeta.Column(1).CenterVertical());
        var titleBlock = CollectionTitleBlock = TrackDetailController.DetailPageHeading(CollectionPlay, CollectionTitle, CollectionMetadataLine);
        var coverFrame = Ui.Artwork.ArtworkPreviewButton(CollectionCover, () => Ui.LibraryView.State.Displayed?.Title,
            () => Ui.LibraryView.State.Displayed is { } item ? ArtworkLoader.CollectionArtworkUrl(item) : null, out Ui.Artwork.CollectionCoverMenu);
        Ui.Artwork.CollectionCoverMenu.HideUnavailableItems = true;
        var more = CollectionMore = TrackButtons.Icon(Icons.View("dots-three", 22), () => { }, TrackButtons.Glass, 44);
        CollectionMenus.AttachHeader(more, EnqueueDisplayedCollection,
            () => Ui.LibraryView.State.Collection?.Items.Any(item => item.Track != null) == true,
            Ui.DialogsView.Editor.Open, () => Ui.Runtime.Run(Ui.DialogsView.Edits.PickArtworkAsync), Ui.DialogsView.Edits.CanEdit,
            () => Ui.LibraryView.State.Displayed?.Playlist is { } playlist && Ui.Runtime.Api.Session is { } session
                ? (playlist.Title, () => Ui.Runtime.Run(() => Ui.DialogsView.Edits.DeleteAsync(playlist.Id, session))) : null,
            () => Ui.OpenSoundCloudPage(Ui.LibraryView.State.Displayed?.Playlist?.PermalinkUrl),
            () => ShareContent.TrackLink(Ui.LibraryView.State.Displayed?.Playlist?.PermalinkUrl) != null);
        Ui.Social.CreateCollectionActionButtons();
        CollectionMixQueue = TrackButtons.Icon(Icons.View("queue", 20), EnqueueDisplayedCollection, TrackButtons.Glass, 44)
            .Hint(UiText.Get("queue.actions.addMix")).CenterVertical().IsVisible(false);
        var details = new Grid().Columns("3*,*").Rows("*,100").Spacing(12);
        details.ColumnDefinitions[1].MaxWidth = 168;
        var hero = CollectionHero = new TrackPageColumns(
            details.Children(
                titleBlock.Column(0).Top(), CollectionTags.Column(1),
                new Grid().Columns("*,100").Rows("*").ColumnSpan(2).Row(1).Spacing(12).Children(
                    new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Column(0).Left().Bottom().Children(
                        Ui.CollectionView.CollectionSocialActions = TrackButtons.Connected(Ui.Social.CollectionLike, Ui.Social.CollectionRepost),
                        CollectionShare = TrackButtons.Icon(Icons.View("arrow-square-out", 20), () => { if (Ui.LibraryView.State.Displayed is { } item) Ui.DialogsView.ShareDialog.Open(item); }, TrackButtons.Glass, 44).Hint(UiText.Get("common.share")).CenterVertical(),
                        CollectionFollow = Ui.Social.ArtistFollowButton(() => CollectionAuthor, TrackButtons.Glass, 44).CenterVertical(), CollectionMixQueue, more.CenterVertical()),
                    CollectionStats.Column(1))),
            coverFrame, true, CollectionBackdrop,
            collectionScrim = new Border().Background(ArtworkBackdrop.CardScrim),
            collectionSheen = new ArtworkGlassSheen())
            { HeroArtworkMinWidth = 224, HeroArtworkMaxWidth = 280 }.Initialize();
        Ui.Artwork.CollectionGlass = LibraryCards.AttachCardGlass(hero, CollectionBackdrop);
        var header = collectionHeroShadow = new CardShadow(collectionHeroFrame = new Border().CornerRadius(20).ClipToBounds().BorderThickness(0).Background(ShellAppearance.Raised).Child(hero))
            .Margin(-12, -8, -12, -16);
        collectionFilterGlyph = new SearchActivityGlyph(TrackButtons.OnSurface);
        CollectionFilterDebounce = new(() =>
        {
            Ui.LibraryView.State.CollectionFilter = CollectionFilter.Text; RefreshCollectionTracks();
            CollectionScroll?.SetScrollOffsets(0, 0);
            collectionFilterGlyph.SetLoading(false);
        });
        CollectionFilter = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder"))
            .OnTextChanged(value =>
            {
                CollectionFilterDebounce.Schedule(string.IsNullOrWhiteSpace(value));
                collectionFilterGlyph.SetLoading(CollectionFilterDebounce.Pending);
            });
        CollectionFilter.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; CollectionFilterDebounce.Flush(); } });
        CollectionEmpty = new TextBlock().FontSize(14).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).Margin(8, 12, 0, 0).Top().IsVisible(false);
        CollectionTools = new Grid().Columns("*,Auto,320").Rows("Auto").Spacing(16).Children(
            new TextBlock().Text(UiText.Get("common.tracks")).FontSize(22).Bold().Margin(8, 0, 0, 0).CenterVertical().Column(0),
            Ui.Likes.TrackViewSwitch(Ui.LibraryView.State.CollectionMode).Column(1), MaterialSearchField.CreateGlass(CollectionFilter, liveGlass: true, activity: collectionFilterGlyph).Column(2));
        CollectionDescriptionScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).MaxHeight(180).Content(CollectionDescription);
        CollectionDescriptionHost = new StackPanel().Vertical().Spacing(4).Margin(24, 0, 24, 0)
            .Children(CollectionDescriptionScroll,
                CollectionDescriptionToggle);
        return new DockPanel().LastChildFill().Spacing(18).Children(header.DockTop(), CollectionDescriptionHost.DockTop(), CollectionTools.DockTop(),
            new Grid().Columns("*").Rows("*").Children(CollectionTrackList, CollectionTrackCards, CollectionTrackWaves, CollectionEmpty));
    }

    private const double CollectionTrackHeight = 64;

    private ItemsControl CreateCollectionTrackList()
    {
        var result = ShellAppearance.ViewportList().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = CollectionTrackHeight }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0));
        result.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            CompactTrackRow row = null!;
            row = Ui.Rows.CreateCompactTrackRow(track => Ui.Runtime.Run(() => PlayCollectionTrackAsync(track, row.SourceIndex)), collectionRow: true);
            context.Register("row", row.Root); return row.Root;
        }, (_, entry, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            row.SourceIndex = entry.Position;
            Ui.Rows.BindCompactTrackRow(row, entry.Track);
        }, (_, _, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            row.SourceIndex = -1; Ui.Rows.BindCompactTrackRow(row, null);
        });
        return result;
    }

    internal async Task PlayCollectionTrackAsync(SoundCloudTrack track, int sourceIndex)
    {
        if (!Ui.LibraryView.State.PlaylistVisible.Value || Ui.Navigation.CurrentPage.Value != Page.LibraryCollection) return;
        if (Ui.Likes.IsCurrentTrack(track))
        { await Ui.Playback.ToggleAsync(); return; }
        Ui.Queue.SetQueue(track, sourceIndex, refreshPresentation: Ui.PlaybackState.AudioPlayer == null || !Ui.Identity.CanUseWorkspace);
        await Ui.Playback.PlayAsync(track);
    }

    internal void RefreshCollectionTracks()
    {
        if (!Ui.LibraryView.State.PlaylistVisible.Value) return;
        var filter = Ui.LibraryView.State.CollectionFilter.Trim();
        var entries = Ui.LibraryView.State.FilteredCollection();
        Ui.Lists.SetPageItems(CollectionTrackList, entries, LoadingRowStyle.Compact);
        Ui.Lists.SetPageItems(CollectionTrackCards, entries, LoadingRowStyle.Card);
        Ui.Lists.SetPageItems(CollectionTrackWaves, entries, LoadingRowStyle.Waveform);
        // The fixed-height presenter retains its last arranged rows when its
        // source becomes empty. Hide the entire list, including retained paint
        // and hit targets, until the filter has rows to arrange again.
        CollectionTrackList.IsVisible = entries.Length > 0 && Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.List;
        CollectionTrackCards.IsVisible = entries.Length > 0 && Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Cards;
        CollectionTrackWaves.IsVisible = entries.Length > 0 && Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.Waveform;
        Ui.Library.CollectionLoadingView.Skeleton.CompactList = Ui.LibraryView.State.CollectionMode.Value == TrackViewMode.List;
        Ui.Library.CollectionLoadingView.Skeleton.SetGeometry(collectionTrackArtworkSize, Math.Max(1, (int)(CollectionTrackCards.ActualWidth / (collectionTrackArtworkSize + 24))), Ui.LibraryView.State.CollectionMode.Value != TrackViewMode.Cards);
        CollectionEmpty.Text = filter.Length > 0 ? UiText.Get("collection.filter.empty") : UiText.Get("collection.empty.tracks");
        CollectionEmpty.IsVisible = entries.Length == 0;
        CollectionPlay.IsEnabled = entries.Length > 0;
        RefreshCollectionPlayback();
    }

    internal void RefreshCollectionDescription()
    {
        CollectionDescription.MaxHeight = Ui.LibraryView.State.DescriptionExpanded ? double.PositiveInfinity : 48;
        CollectionDescriptionToggle.IsVisible = CollectionDescription.Text.Length > 180 || CollectionDescription.Text.Count(c => c == '\n') > 1;
        ((TextBlock)CollectionDescriptionToggle.Content!).Text = Ui.LibraryView.State.DescriptionExpanded ? UiText.Get("common.collapse") : UiText.Get("common.learnMore");
        RefreshCollectionDescriptionGeometry();
    }

    internal void RefreshCollectionDescriptionGeometry()
    {
        if (CollectionDescriptionHost.Parent is not DockPanel panel || panel.ActualHeight <= 0 || CollectionTools.ActualHeight <= 0) return;
        var toggleHeight = CollectionDescriptionToggle.IsVisible ? CollectionDescriptionToggle.Height + CollectionDescriptionHost.Spacing : 0;
        var spaceBelow = panel.Bounds.Bottom - CollectionDescriptionScroll.Bounds.Y;
        // Keep two compact track rows visible below the filter when the description opens.
        var reserved = toggleHeight + 2 * panel.Spacing + CollectionTools.ActualHeight + 2 * CollectionTrackHeight;
        CollectionDescriptionScroll.MaxHeight = Math.Clamp(spaceBelow - reserved, 48, 180);
    }

    private void EnqueueDisplayedCollection() =>
        Ui.Library.EnqueueCollectionTracks(Ui.LibraryView.State.Collection?.Items.Select(item => item.Track).OfType<SoundCloudTrack>() ?? []);

    internal void SetCollectionPresentation(LibraryItem? item)
    {
        if (Ui.LibraryView.State.Displayed?.Key != item?.Key)
        {
            CollectionBackdrop.Source = null; CollectionBackdrop.Opacity = 0;
            Ui.Artwork.CollectionGlass?.RefreshArtwork();
            CollectionFilter.Text = "";
            Ui.Social.CollectionActionStatusKey = null;
        }
        Ui.LibraryView.State.Present(Ui.Navigation.CurrentPage.Value, item);
        if (!Ui.LibraryView.State.PlaylistVisible.Value) return;
        CollectionTitle.Text = item!.Title; CollectionAuthorLabel.Text = item.Playlist?.User?.Username ?? item.Subtitle;
        var playlist = item.Playlist!;
        var system = LibraryItemRules.IsSystemCollection(item);
        CollectionTitle.FontSize = 28;
        CollectionTitle.Height = system ? 36 : double.NaN;
        CollectionTitle.MaxHeight = system ? 36 : 70;
        CollectionTitle.TextWrapping = system ? TextWrapping.NoWrap : TextWrapping.Wrap;
        CollectionTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        CollectionPlay.IsVisible = true;
        CollectionAuthorLabel.IsVisible = !system;
        CollectionFollow.IsVisible = CollectionMore.IsVisible = !system;
        Ui.CollectionView.CollectionSocialActions.IsVisible = !system && !playlist.IsPrivate;
        CollectionMixQueue.IsVisible = system;
        CollectionMetadataLine.Spacing(system ? 0 : 6);
        var data = Ui.LibraryView.State.Collection?.Items.Select(entry => entry.Track).OfType<SoundCloudTrack>().ToArray() ?? [];
        var tags = string.Join("  ", PlaylistMetadata.MixTags(playlist, data).Select(tag => "#" + tag));
        CollectionTags.Text = tags;
        CollectionTags.IsVisible = tags.Length > 0;
        CollectionTitleBlock.ColumnSpan(CollectionTags.IsVisible ? 1 : 2);
        CollectionTags.Hint(tags);
        var count = Math.Max(playlist.TrackCount, data.Length);
        var milliseconds = playlist.Duration > 0 ? playlist.Duration : data.Sum(track => track.Duration);
        CollectionCount.Text = count.ToString();
        CollectionCount.FontSize = count < 10000 ? 28 : count < 1000000 ? 21 : 14;
        CollectionCountLabel.Text = UiText.Plural(count, "collection.trackLabel");
        CollectionDuration.Text = milliseconds > 0 || count == 0 ? TrackText.FormatTime(milliseconds / 1000) : "";
        CollectionDuration.IsVisible = CollectionDuration.Text.Length > 0;
        var artists = system ? PlaylistMetadata.MixArtists(playlist, data) : "";
        var details = UiText.Join(" · ", new[] { playlist.IsPrivate ? UiText.Get("privacy.private") : null, TrackText.DetailAge(playlist.CreatedAt ?? playlist.LastModified) }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        CollectionMeta.Text = system ? artists : details.Length > 0 ? UiText.Compose($"· {details}") : "";
        CollectionDescription.Text = playlist.Description ?? playlist.ShortDescription ?? "";
        CollectionDescriptionHost.IsVisible = CollectionDescription.IsVisible = !string.IsNullOrWhiteSpace(CollectionDescription.Text) &&
            (!system || CollectionDescription.Text.Trim() != artists);
        RefreshCollectionDescription();
        Ui.Artwork.Covers.SetCollectionArtwork(CollectionCover, item);
        var generation = Ui.Navigation.NavigationGeneration;
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
            if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || !ReferenceEquals(Ui.LibraryView.State.Displayed, item)) return;
            Ui.Artwork.Covers.SetCollectionArtwork(CollectionCover, item, source, finished: true);
            var background = source == null ? null : await Ui.Search.SearchBackdrops.GetValue(source, artwork => Task.Run(() =>
            {
                try { return ArtworkBackdrop.Create(artwork); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
            }, Ui.Runtime.Lifetime.Token));
            if (Ui.Runtime.IsDisposed || generation != Ui.Navigation.NavigationGeneration || !ReferenceEquals(Ui.LibraryView.State.Displayed, item)) return;
            CollectionBackdrop.Source = background; CollectionBackdrop.Opacity = background == null ? 0 : 1;
            Ui.Artwork.CollectionGlass?.RefreshArtwork();
        });
        RefreshCollectionPlayback(); Ui.Social.RefreshFollowingButtons(); Ui.Social.RefreshCollectionActions();
        Ui.Runtime.Run(Ui.Social.LoadCollectionActionsAsync);
    }

    internal void RefreshCollectionPlayback()
    {
        if (CollectionPlay == null || !Ui.LibraryView.State.PlaylistVisible.Value) return;
        var playing = Ui.Queue.State.Context?.Key == Ui.LibraryView.State.Displayed?.Key && Ui.Queue.QueueMatchesPageFilter && Ui.PlaybackState.IsPlaying.Value;
        CollectionPlayIcon.Source = Icons.Source(playing ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
        var label = LibraryItemRules.IsSystemCollection(Ui.LibraryView.State.Displayed) ? UiText.Get("collection.kind.mix") : UiText.Get("collection.kind.playlist");
        CollectionPlay.Hint(UiText.Compose($"{(playing ? UiText.Get("playback.pausePrefix") : UiText.Get("playback.playPrefix"))}{label}"));
        CollectionPlay.IsEnabled = Ui.LibraryView.State.Collection?.Items.Any(item => item.Track != null && TrackFilter.Matches(item.Track, Ui.LibraryView.State.CollectionFilter)) == true;
        CollectionMixQueue.IsEnabled = Ui.LibraryView.State.Collection?.Items.Any(item => item.Track != null) == true;
        foreach (var (tile, position) in CollectionTrackTiles.Values)
            RefreshCollectionTrackTile(tile, position);
    }

    internal async Task PlayDisplayedCollectionAsync()
    {
        if (Ui.LibraryView.State.Displayed == null || Ui.Navigation.CurrentPage.Value != Page.LibraryCollection) return;
        if (Ui.Queue.State.Context?.Key == Ui.LibraryView.State.Displayed.Key && Ui.PlaybackState.CurrentTrack != null && Ui.Queue.QueueMatchesPageFilter) { await Ui.Playback.ToggleAsync(); return; }
        var first = Ui.LibraryView.State.Collection?.Items.Select((item, index) => (item.Track, index))
            .FirstOrDefault(item => item.Track != null && TrackFilter.Matches(item.Track, Ui.LibraryView.State.CollectionFilter));
        if (first?.Track is not { } track) return;
        Ui.Queue.SetQueue(track, first.Value.index); await Ui.Playback.PlayAsync(track, queueAdvance: true);
    }
}
