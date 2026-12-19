using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Text;
using Pookie.SoundCloud;
using Pookie.App.Playback;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly ObservableValue<bool> playlistCollectionVisible = new(false);
    private readonly Storage.ResourceCache<string, CollectionDetail> collectionDetails = new(64, new Storage.CacheBudget(16 * 1024 * 1024), detail => 512L + detail.Tracks.Tracks.Length * 1024L);
    private ItemsControl collectionTrackList = null!;
    private ItemsControl collectionTrackCards = null!;
    private ItemsControl collectionTrackWaves = null!;
    private readonly ObservableValue<TrackViewMode> collectionMode = new(TrackViewMode.List);
    private readonly Dictionary<Grid, (LikedTrackRow Row, int Position)> collectionWaveRows = [];
    private readonly Dictionary<Button, (LikedTrackTile Tile, int Position)> collectionTrackTiles = [];
    private double collectionTrackArtworkSize = 176;
    private Image collectionCover = null!, collectionBackdrop = null!, collectionPlayIcon = null!;
    private TextBlock collectionTitle = null!, collectionAuthor = null!, collectionMeta = null!, collectionDescription = null!;
    private Button collectionPlay = null!, collectionShare = null!, collectionDescriptionToggle = null!;
    private TrackPageColumns collectionHero = null!;
    private Grid collectionTitleBlock = null!, collectionMetadataLine = null!, collectionTools = null!;
    private TextBlock collectionTags = null!, collectionCount = null!, collectionCountLabel = null!, collectionDuration = null!;
    private ExpandedGlassSurface collectionStats = null!;
    private Border collectionHeroFrame = null!, collectionScrim = null!;
    private CardShadow collectionHeroShadow = null!;
    private ArtworkGlassSheen collectionSheen = null!;
    private Button collectionFollow = null!, collectionMore = null!, collectionMixQueue = null!;
    private FrameworkElement collectionSocialActions = null!;
    private TextBox collectionFilter = null!;
    private DebouncedAction collectionFilterDebounce = null!;
    private SearchActivityGlyph collectionFilterGlyph = null!;
    private StackPanel collectionDescriptionHost = null!;
    private ScrollViewer collectionDescriptionScroll = null!;
    private TextBlock collectionEmpty = null!;
    private string collectionFilterText = "";
    private bool collectionDescriptionExpanded;
    private DispatcherTimer? libraryHoverTimer;
    private double libraryHoverOffset;
    private long lastLibraryHoverMovement;
    private bool libraryHoverSuspended;
    private bool playbackViewportMoving;
    private sealed record CollectionTrackEntry(SoundCloudTrack Track, int Position);
    private LibraryItem? displayedCollection;
    private SoundCloudUser? CollectionAuthor => displayedCollection?.Playlist?.User;
    private ItemsControl CollectionTrackView => collectionMode.Value switch { TrackViewMode.Waveform => collectionTrackWaves, TrackViewMode.List => collectionTrackList, _ => collectionTrackCards };
    private ScrollViewer? CollectionScroll => (playlistCollectionVisible.Value ? CollectionTrackView : collectionGrid).FindVisualChild<ScrollViewer>() as ScrollViewer;
    private bool LibraryHoverViewsVisible => workspace.IsVisible && (OperatingSystem.IsLinux() && page.Value is Page.UserProfile or Page.Home ||
        page.Value == Page.LibraryTracks && (likesMode.Value != TrackViewMode.Waveform || OperatingSystem.IsWindows()) ||
        page.Value == Page.LibraryCollection && playlistCollectionVisible.Value &&
        (collectionMode.Value == TrackViewMode.List || OperatingSystem.IsLinux() ||
            OperatingSystem.IsWindows() && collectionMode.Value == TrackViewMode.Waveform));
    private bool TrackPreviewCanMove => OperatingSystem.IsLinux() && workspace.IsVisible && page.Value == Page.Track;
    private bool PlaybackScrollVisible => OperatingSystem.IsLinux() && workspace.IsVisible &&
        !TrackDialogVisible && !expandedHost.IsVisible && (audioPreparing || audioReady && !paused);
    private bool LibraryPointerPaused => libraryHoverSuspended || TrackDialogVisible;

    private bool UsesCompactHoverPause(CompactTrackRow row) => row.CollectionRow || likedCompactList.IsAncestorOf(row.Root) ||
        OperatingSystem.IsLinux() && (userOverview.IsAncestorOf(row.Root) || homeChartColumns.IsAncestorOf(row.Root));

    private void ObserveLibraryPointerMotion()
    {
        if (disposed) return;
        var offset = shellScroll.VerticalOffset;
        if (offset == libraryHoverOffset) return;
        libraryHoverOffset = offset;
        if (OperatingSystem.IsLinux()) startupHeader.InvalidateBackdrop();
        var wasPlaybackViewportMoving = playbackViewportMoving;
        playbackViewportMoving = PlaybackScrollVisible;
        if (!LibraryHoverViewsVisible && !TrackPreviewCanMove && !playbackViewportMoving) return;
        lastLibraryHoverMovement = Environment.TickCount64;
        if (libraryHoverSuspended)
        {
            if (wasPlaybackViewportMoving != playbackViewportMoving) RefreshLibraryPointerRows();
            return;
        }

        // Scrolling can put several rows per second under a stationary
        // pointer. Their hover animations and glass captures can wait for
        // the row the pointer actually comes to rest on.
        libraryHoverSuspended = true;
        if (libraryHoverTimer == null)
        {
            libraryHoverTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80));
            libraryHoverTimer.Tick += ResumeLibraryPointer;
        }
        libraryHoverTimer.Start();
        RefreshLibraryPointerRows();
    }

    private void ResumeLibraryPointer()
    {
        if ((LibraryHoverViewsVisible || TrackPreviewCanMove || PlaybackScrollVisible) &&
            Environment.TickCount64 - lastLibraryHoverMovement < 90) return;
        playbackViewportMoving = false;
        libraryHoverTimer?.Stop();
        libraryHoverSuspended = false;
        RefreshLibraryPointerRows();
        if (OperatingSystem.IsWindows() && likedRows.Count != 0) ScheduleCardGlass();
        ApplyPendingPlayerPalette();
        if (queuePresentationPending) RefreshQueue();
    }

    private void RefreshLibraryPointerRows()
    {
        foreach (var row in compactTrackRows)
            if ((row.Hovered || row.Trailing.Animating) && UsesCompactHoverPause(row)) RefreshCompactTrackRow(row);
        foreach (var tile in likedTiles.Values)
            if (tile.Root.IsMouseOver) tile.RefreshHover();
        if (OperatingSystem.IsLinux())
        {
            trackWaveCommentPreview.SetTranslationInProgress(libraryHoverSuspended && TrackPreviewCanMove);
            var movingCollectionTools = libraryHoverSuspended && page.Value == Page.LibraryCollection &&
                (playbackViewportMoving ||
                    collectionMode.Value == TrackViewMode.Waveform && IsSystemCollection(displayedCollection));
            VisualTree.Visit(collectionTools, element =>
            {
                if (element is GlassToolGroup tool) tool.SetTranslationInProgress(movingCollectionTools);
            });
            foreach (var (tile, _) in collectionTrackTiles.Values)
                if (tile.Root.IsMouseOver) tile.RefreshHover();
        }
        foreach (var row in likedRows.Values)
            if (row.PauseHoverOnScroll) RefreshWaveRowMotion(row);
    }

    private FrameworkElement PlaylistCollectionPage()
    {
        collectionTrackList = CreateCollectionTrackList();
        collectionTrackCards = CreateCollectionTrackCards();
        collectionTrackWaves = CreateCollectionTrackWaves();
        collectionMode.Changed += () => { RefreshCollectionTracks(); CollectionScroll?.SetScrollOffsets(0, 0); };
        collectionCover = new Image().StretchMode(Stretch.UniformToFill);
        collectionTags = new TextBlock().FontSize(16).SemiBold().Foreground(Color.FromArgb(184, 255, 255, 255))
            .TextAlignment(TextAlignment.Right).TextWrapping(TextWrapping.Wrap).MaxHeight(44).TextTrimming(TextTrimming.CharacterEllipsis).Right().Top();
        collectionCount = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(28).Bold().CenterHorizontal();
        collectionCountLabel = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(11).Bold().CenterHorizontal();
        // The «р» in every count label paints 2 DIPs below its trimmed baseline.
        collectionDuration = new TextBlock().LineBoxTrim(LineBoxTrim.CapAndBaseline).FontSize(13).SemiBold().Opacity(.72).Margin(0, 2, 0, 0).CenterHorizontal();
        collectionStats = new ExpandedGlassSurface().Width(100).Height(100).CornerRadius(50).Padding(0)
            .Background(TrackButtons.GlassSurface).BorderThickness(0).Right().Bottom().IsHitTestVisible(false)
            .Content(new StackPanel().Vertical().Spacing(6).Center().Children(collectionCount, collectionCountLabel, collectionDuration));
        collectionBackdrop = new Image().StretchMode(Stretch.UniformToFill).IsHitTestVisible(false);
        collectionBackdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 240)];
        collectionTitle = new CommentTextBlock().FontSize(28).Bold().TextWrapping(TextWrapping.Wrap).MaxHeight(70).TextTrimming(TextTrimming.CharacterEllipsis);
        collectionAuthor = DetailSubtitle();
        collectionMeta = DetailSubtitle();
        collectionDescription = new TextBlock().FontSize(14).FontWeight(FontWeight.Normal).Foreground(Muted).TextWrapping(TextWrapping.Wrap).MaxHeight(48).TextTrimming(TextTrimming.CharacterEllipsis);
        collectionPlayIcon = Icons.View("play-solid", 28, TrackButtons.OnSurface).Center();
        collectionPlay = TrackButtons.Icon(collectionPlayIcon,
            () => Run(PlayDisplayedCollectionAsync), TrackButtons.Glass, 64);
        AttachUserLink(collectionAuthor, () => CollectionAuthor);
        collectionAuthor.Focusable = collectionAuthor.IsTabStop = true;
        collectionAuthor.KeyDown += e =>
        {
            if (e.Handled || e.Key is not (Key.Enter or Key.Space) || CollectionAuthor is not { Id: > 0 } user) return;
            e.Handled = true; Run(() => OpenUserProfileAsync(user));
        };
        collectionDescriptionToggle = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.learnMore")).FontSize(13), () =>
        {
            collectionDescriptionExpanded = !collectionDescriptionExpanded;
            RefreshCollectionDescription();
        }, TrackButtons.Text, 32).Padding(0).Left();
        collectionMetadataLine = new Grid().Columns("Auto,*").Rows("Auto").Height(21).Spacing(6).Children(
            collectionAuthor.Column(0).Left().CenterVertical(), collectionMeta.Column(1).CenterVertical());
        var titleBlock = collectionTitleBlock = DetailPageHeading(collectionPlay, collectionTitle, collectionMetadataLine);
        var coverFrame = ArtworkPreviewButton(collectionCover, () => displayedCollection?.Title,
            () => displayedCollection is { } item ? CollectionArtworkUrl(item) : null, out collectionCoverMenu);
        collectionCoverMenu.HideUnavailableItems = true;
        var more = collectionMore = TrackButtons.Icon(Icons.View("dots-three", 22), () => { }, TrackButtons.Glass, 44);
        var menu = PopupAppearance.CreateMenu(MenuPlacement.Below);
        menu.HideUnavailableItems = true;
        void MenuItem(string id, string label, string icon, Action execute, Func<bool> enabled)
        {
            var command = PopupAppearance.MenuCommand("pookie.collection." + id, label, icon);
            more.Commands.Register(command, execute, enabled); menu.Item(command);
        }
        MenuItem("queue", UiText.Get("queue.actions.add"), "queue", EnqueueDisplayedCollection, () => activeCollection?.Items.Any(item => item.Track != null) == true);
        MenuItem("edit", UiText.Get("playlist.edit.action"), "text-align-left", () => OpenPlaylistEditor(), CanEditDisplayedPlaylist);
        MenuItem("artwork", UiText.Get("playlist.actions.changeArtwork"), "image", () => Run(PickPlaylistArtworkAsync), CanEditDisplayedPlaylist);
        var delete = PopupAppearance.MenuCommand("pookie.collection.delete", UiText.Get("playlist.delete.action"), "trash");
        menu.ConfirmationCommand = delete;
        more.Commands.Register(delete, () =>
        {
            if (!CanEditDisplayedPlaylist() || displayedCollection?.Playlist is not { } playlist || api.Session is not { } session) return;
            menu.ShowConfirmation(UiText.Get("common.confirmation"), UiText.Format("playlist.delete.confirmation", playlist.Title), UiText.Get("common.delete"),
                () => Run(() => DeletePlaylistAsync(playlist.Id, session)));
        }, CanEditDisplayedPlaylist);
        menu.Item(delete);
        MenuItem("open", UiText.Get("links.openInSoundCloud"), "arrow-square-out", () => OpenSoundCloudPage(displayedCollection?.Playlist?.PermalinkUrl),
            () => TrackLink(displayedCollection?.Playlist?.PermalinkUrl) != null);
        PopupAppearance.Attach(more, menu); more.OnClick(() => menu.Toggle(more));
        CreateCollectionActionButtons();
        collectionMixQueue = TrackButtons.Icon(Icons.View("queue", 20), EnqueueDisplayedCollection, TrackButtons.Glass, 44)
            .Hint(UiText.Get("queue.actions.addMix")).CenterVertical().IsVisible(false);
        var details = new Grid().Columns("3*,*").Rows("*,100").Spacing(12);
        details.ColumnDefinitions[1].MaxWidth = 168;
        var hero = collectionHero = new TrackPageColumns(
            details.Children(
                titleBlock.Column(0).Top(), collectionTags.Column(1),
                new Grid().Columns("*,100").Rows("*").ColumnSpan(2).Row(1).Spacing(12).Children(
                    new StackPanel().Horizontal().Spacing(TrackButtons.ActionSpacing).Column(0).Left().Bottom().Children(
                        collectionSocialActions = TrackButtons.Connected(collectionLike, collectionRepost),
                        collectionShare = TrackButtons.Icon(Icons.View("arrow-square-out", 20), () => { if (displayedCollection is { } item) OpenShare(item); }, TrackButtons.Glass, 44).Hint(UiText.Get("common.share")).CenterVertical(),
                        collectionFollow = ArtistFollowButton(() => CollectionAuthor, TrackButtons.Glass, 44).CenterVertical(), collectionMixQueue, more.CenterVertical()),
                    collectionStats.Column(1))),
            coverFrame, true, collectionBackdrop,
            collectionScrim = new Border().Background(ArtworkBackdrop.CardScrim),
            collectionSheen = new ArtworkGlassSheen())
            { HeroArtworkMinWidth = 224, HeroArtworkMaxWidth = 280 }.Initialize();
        collectionGlass = AttachCardGlass(hero, collectionBackdrop);
        var header = collectionHeroShadow = new CardShadow(collectionHeroFrame = new Border().CornerRadius(20).ClipToBounds().BorderThickness(0).Background(Raised).Child(hero))
            .Margin(-12, -8, -12, -16);
        collectionFilterGlyph = new SearchActivityGlyph(TrackButtons.OnSurface);
        collectionFilterDebounce = new(() =>
        {
            collectionFilterText = collectionFilter.Text; RefreshCollectionTracks();
            CollectionScroll?.SetScrollOffsets(0, 0);
            collectionFilterGlyph.SetLoading(false);
        });
        collectionFilter = new TextBox().Placeholder(UiText.Get("collection.filter.placeholder"))
            .OnTextChanged(value =>
            {
                collectionFilterDebounce.Schedule(string.IsNullOrWhiteSpace(value));
                collectionFilterGlyph.SetLoading(collectionFilterDebounce.Pending);
            });
        collectionFilter.OnKeyDown(e => { if (e.Key == Key.Enter) { e.Handled = true; collectionFilterDebounce.Flush(); } });
        collectionEmpty = new TextBlock().FontSize(14).Foreground(Muted).TextWrapping(TextWrapping.Wrap).Margin(8, 12, 0, 0).Top().IsVisible(false);
        collectionTools = new Grid().Columns("*,Auto,320").Rows("Auto").Spacing(16).Children(
            new TextBlock().Text(UiText.Get("common.tracks")).FontSize(22).Bold().Margin(8, 0, 0, 0).CenterVertical().Column(0),
            TrackViewSwitch(collectionMode).Column(1), MaterialSearchField.CreateGlass(collectionFilter, liveGlass: true, activity: collectionFilterGlyph).Column(2));
        collectionDescriptionScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).MaxHeight(180).Content(collectionDescription);
        collectionDescriptionHost = new StackPanel().Vertical().Spacing(4).Margin(24, 0, 24, 0)
            .Children(collectionDescriptionScroll,
                collectionDescriptionToggle);
        return new DockPanel().LastChildFill().Spacing(18).Children(header.DockTop(), collectionDescriptionHost.DockTop(), collectionTools.DockTop(),
            new Grid().Columns("*").Rows("*").Children(collectionTrackList, collectionTrackCards, collectionTrackWaves, collectionEmpty));
    }

    private const double CollectionTrackHeight = 64;

    private ItemsControl CreateCollectionTrackList()
    {
        var result = ViewportList().Items(Array.Empty<CollectionTrackEntry>(), entry => entry.Track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = CollectionTrackHeight }).Background(Color.Transparent).BorderThickness(0).Padding(0)
            .ItemPadding(new Thickness(0));
        result.ItemTemplate = new DelegateTemplate<CollectionTrackEntry>(context =>
        {
            CompactTrackRow row = null!;
            row = CreateCompactTrackRow(track => Run(() => PlayCollectionTrackAsync(track, row.SourceIndex)), collectionRow: true);
            context.Register("row", row.Root); return row.Root;
        }, (_, entry, _, context) =>
        {
            var row = compactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            row.SourceIndex = entry.Position;
            BindCompactTrackRow(row, entry.Track);
        }, (_, _, _, context) =>
        {
            var row = compactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            row.SourceIndex = -1; BindCompactTrackRow(row, null);
        });
        return result;
    }

    private async Task PlayCollectionTrackAsync(SoundCloudTrack track, int sourceIndex)
    {
        if (!playlistCollectionVisible.Value || page.Value != Page.LibraryCollection) return;
        if (IsCurrentTrack(track))
        { await ToggleAsync(); return; }
        SetQueue(track, sourceIndex, refreshPresentation: player == null || !CanUseWorkspace);
        await PlayAsync(track);
    }

    private void RefreshCollectionTracks()
    {
        if (!playlistCollectionVisible.Value) return;
        var filter = collectionFilterText.Trim();
        var matches = TrackFilter.CreateMatcher(filter);
        var entries = (activeCollection?.Items ?? []).Select((item, index) => (item.Track, index))
            .Where(item => item.Track != null && matches(item.Track))
            .Select(item => new CollectionTrackEntry(item.Track!, item.index)).ToArray();
        SetPageItems(collectionTrackList, entries, LoadingRowStyle.Compact);
        SetPageItems(collectionTrackCards, entries, LoadingRowStyle.Card);
        SetPageItems(collectionTrackWaves, entries, LoadingRowStyle.Waveform);
        // The fixed-height presenter retains its last arranged rows when its
        // source becomes empty. Hide the entire list, including retained paint
        // and hit targets, until the filter has rows to arrange again.
        collectionTrackList.IsVisible = entries.Length > 0 && collectionMode.Value == TrackViewMode.List;
        collectionTrackCards.IsVisible = entries.Length > 0 && collectionMode.Value == TrackViewMode.Cards;
        collectionTrackWaves.IsVisible = entries.Length > 0 && collectionMode.Value == TrackViewMode.Waveform;
        collectionLoadingView.Skeleton.CompactList = collectionMode.Value == TrackViewMode.List;
        collectionLoadingView.Skeleton.SetGeometry(collectionTrackArtworkSize, Math.Max(1, (int)(collectionTrackCards.ActualWidth / (collectionTrackArtworkSize + 24))), collectionMode.Value != TrackViewMode.Cards);
        collectionEmpty.Text = filter.Length > 0 ? UiText.Get("collection.filter.empty") : UiText.Get("collection.empty.tracks");
        collectionEmpty.IsVisible = entries.Length == 0;
        collectionPlay.IsEnabled = entries.Length > 0;
        RefreshCollectionPlayback();
    }

    private void RefreshCollectionDescription()
    {
        collectionDescription.MaxHeight = collectionDescriptionExpanded ? double.PositiveInfinity : 48;
        collectionDescriptionToggle.IsVisible = collectionDescription.Text.Length > 180 || collectionDescription.Text.Count(c => c == '\n') > 1;
        ((TextBlock)collectionDescriptionToggle.Content!).Text = collectionDescriptionExpanded ? UiText.Get("common.collapse") : UiText.Get("common.learnMore");
        RefreshCollectionDescriptionGeometry();
    }

    private void RefreshCollectionDescriptionGeometry()
    {
        if (collectionDescriptionHost.Parent is not DockPanel panel || panel.ActualHeight <= 0 || collectionTools.ActualHeight <= 0) return;
        var toggleHeight = collectionDescriptionToggle.IsVisible ? collectionDescriptionToggle.Height + collectionDescriptionHost.Spacing : 0;
        var spaceBelow = panel.Bounds.Bottom - collectionDescriptionScroll.Bounds.Y;
        // Keep two compact track rows visible below the filter when the description opens.
        var reserved = toggleHeight + 2 * panel.Spacing + collectionTools.ActualHeight + 2 * CollectionTrackHeight;
        collectionDescriptionScroll.MaxHeight = Math.Clamp(spaceBelow - reserved, 48, 180);
    }

    private void EnqueueDisplayedCollection() =>
        EnqueueCollectionTracks(activeCollection?.Items.Select(item => item.Track).OfType<SoundCloudTrack>() ?? []);

    private void SetCollectionPresentation(LibraryItem? item)
    {
        if (displayedCollection?.Key != item?.Key)
        {
            collectionBackdrop.Source = null; collectionBackdrop.Opacity = 0;
            collectionGlass?.RefreshArtwork();
            collectionFilter.Text = ""; collectionFilterText = "";
            collectionDescriptionExpanded = false;
            collectionActionStatusKey = null;
        }
        displayedCollection = item;
        playlistCollectionVisible.Value = page.Value == Page.LibraryCollection && item?.Playlist != null;
        if (!playlistCollectionVisible.Value) return;
        collectionTitle.Text = item!.Title; collectionAuthor.Text = item.Playlist?.User?.Username ?? item.Subtitle;
        var playlist = item.Playlist!;
        var system = IsSystemCollection(item);
        collectionTitle.FontSize = 28;
        collectionTitle.Height = system ? 36 : double.NaN;
        collectionTitle.MaxHeight = system ? 36 : 70;
        collectionTitle.TextWrapping = system ? TextWrapping.NoWrap : TextWrapping.Wrap;
        collectionTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        collectionPlay.IsVisible = true;
        collectionAuthor.IsVisible = !system;
        collectionFollow.IsVisible = collectionMore.IsVisible = !system;
        collectionSocialActions.IsVisible = !system && !playlist.IsPrivate;
        collectionMixQueue.IsVisible = system;
        collectionMetadataLine.Spacing(system ? 0 : 6);
        var data = activeCollection?.Items.Select(entry => entry.Track).OfType<SoundCloudTrack>().ToArray() ?? [];
        var tags = string.Join("  ", MixTags(playlist, data).Select(tag => "#" + tag));
        collectionTags.Text = tags;
        collectionTags.IsVisible = tags.Length > 0;
        collectionTitleBlock.ColumnSpan(collectionTags.IsVisible ? 1 : 2);
        collectionTags.Hint(tags);
        var count = Math.Max(playlist.TrackCount, data.Length);
        var milliseconds = playlist.Duration > 0 ? playlist.Duration : data.Sum(track => track.Duration);
        collectionCount.Text = count.ToString();
        collectionCount.FontSize = count < 10000 ? 28 : count < 1000000 ? 21 : 14;
        collectionCountLabel.Text = UiText.Plural(count, "collection.trackLabel");
        collectionDuration.Text = milliseconds > 0 || count == 0 ? FormatTime(milliseconds / 1000) : "";
        collectionDuration.IsVisible = collectionDuration.Text.Length > 0;
        var artists = system ? MixArtists(playlist, data) : "";
        var details = UiText.Join(" · ", new[] { playlist.IsPrivate ? UiText.Get("privacy.private") : null, DetailAge(playlist.CreatedAt ?? playlist.LastModified) }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        collectionMeta.Text = system ? artists : details.Length > 0 ? UiText.Compose($"· {details}") : "";
        collectionDescription.Text = playlist.Description ?? playlist.ShortDescription ?? "";
        collectionDescriptionHost.IsVisible = collectionDescription.IsVisible = !string.IsNullOrWhiteSpace(collectionDescription.Text) &&
            (!system || collectionDescription.Text.Trim() != artists);
        RefreshCollectionDescription();
        SetCollectionArtwork(collectionCover, item);
        var generation = navigationGeneration;
        Run(async () =>
        {
            var source = await GetCollectionArtworkAsync(item);
            if (disposed || generation != navigationGeneration || !ReferenceEquals(displayedCollection, item)) return;
            SetCollectionArtwork(collectionCover, item, source, finished: true);
            var background = source == null ? null : await searchBackdrops.GetValue(source, artwork => Task.Run(() =>
            {
                try { return ArtworkBackdrop.Create(artwork); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
            }, lifetime.Token));
            if (disposed || generation != navigationGeneration || !ReferenceEquals(displayedCollection, item)) return;
            collectionBackdrop.Source = background; collectionBackdrop.Opacity = background == null ? 0 : 1;
            collectionGlass?.RefreshArtwork();
        });
        RefreshCollectionPlayback(); RefreshFollowingButtons(); RefreshCollectionActions();
        Run(LoadCollectionActionsAsync);
    }

    private void RefreshCollectionPlayback()
    {
        if (collectionPlay == null || !playlistCollectionVisible.Value) return;
        var playing = playbackQueue.Context?.Key == displayedCollection?.Key && QueueMatchesPageFilter && isPlaying.Value;
        collectionPlayIcon.Source = Icons.Source(playing ? "pause-solid" : "play-solid", TrackButtons.OnSurface);
        var label = IsSystemCollection(displayedCollection) ? UiText.Get("collection.kind.mix") : UiText.Get("collection.kind.playlist");
        collectionPlay.Hint(UiText.Compose($"{(playing ? UiText.Get("playback.pausePrefix") : UiText.Get("playback.playPrefix"))}{label}"));
        collectionPlay.IsEnabled = activeCollection?.Items.Any(item => item.Track != null && TrackFilter.Matches(item.Track, collectionFilterText)) == true;
        collectionMixQueue.IsEnabled = activeCollection?.Items.Any(item => item.Track != null) == true;
        foreach (var (tile, position) in collectionTrackTiles.Values)
            RefreshCollectionTrackTile(tile, position);
    }

    private async Task PlayDisplayedCollectionAsync()
    {
        if (displayedCollection == null || page.Value != Page.LibraryCollection) return;
        if (playbackQueue.Context?.Key == displayedCollection.Key && current != null && QueueMatchesPageFilter) { await ToggleAsync(); return; }
        var first = activeCollection?.Items.Select((item, index) => (item.Track, index))
            .FirstOrDefault(item => item.Track != null && TrackFilter.Matches(item.Track, collectionFilterText));
        if (first?.Track is not { } track) return;
        SetQueue(track, first.Value.index); await PlayAsync(track, queueAdvance: true);
    }

}
