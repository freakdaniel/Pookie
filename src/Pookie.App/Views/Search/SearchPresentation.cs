using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class SearchPresentation
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        PageLists Lists,
        SearchPageState SearchState,
        LikedTrackState LikesState,
        TrackRowState RowState,
        WindowSettings Options,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        LibraryPresentation Library,
        SettingsPage SettingsView,
        LikesPage Likes,
        TrackRows Rows,
        Func<CancellationToken> BeginLoad,
        Func<ScrollViewer?> PageContentScroll,
        Func<SoundCloudTrack, Task> OpenTrackAsync,
        Func<ChatMusicController> ChatMusic);

    private readonly Dependencies Ui;

    internal SearchPresentation(Dependencies dependencies) => Ui = dependencies;

    internal LrcRedSearch LyricSearch { get; private set; } = null!;

    internal Task SearchAsync() => SearchAsync(Ui.Options.Preferences.RememberSearchSection ? (SearchSection)Ui.Options.Preferences.LastSearchSection : SearchSection.All);

    internal async Task SearchAsync(SearchSection section)
    {
        if (!Ui.Identity.CanUseWorkspace) return;
        var search = Ui.SearchState.Query.Value.Trim();
        if (search.Length == 0) { Ui.Navigation.Status.Value = UiText.Get("search.input.help"); return; }
        if (Ui.Runtime.Demo) { Ui.Navigation.Status.Value = UiText.Get("demo.search.unavailable"); return; }
        var isLink = SoundCloudWebClient.IsSoundCloudUrl(search);
        if (isLink) { await OpenSearchLinkAsync(search); return; }
        if (Ui.Options.Preferences.LastSearchSection != (int)section)
        { Ui.Options.Preferences = Ui.Options.Preferences with { LastSearchSection = (int)section }; Ui.Options.ConfigurationTimer.Stop(); Ui.Options.ConfigurationTimer.Start(); }
        await Ui.Navigation.PageCoordinator.LoadAsync(new(Page.Search, Search: search, Section: section), async generation =>
        {
            var token = Ui.BeginLoad();
            Ui.SearchState.Section.Value = section; SearchHeading.Value = UiText.Format("search.results.query", search);
            SearchStatus.Value = UiText.Get("search.empty.suggestion");
            var regular = Ui.Runtime.Api.SearchResultsAsync(search, section, token);
            var matches = section is SearchSection.All or SearchSection.Tracks
                ? LyricSearch.FindAsync(search, (title, cancellation) => Ui.Runtime.Api.SearchResultsAsync(title, SearchSection.Tracks, cancellation), token)
                : Task.FromResult(Array.Empty<LyricSearchMatch>());
            await ShowSearchResultsAsync(regular, matches, search, section, generation, token);
        });
    }

    internal void Initialize()
    {
        LyricSearch = new(Ui.Runtime.Http);
    }
    internal readonly Dictionary<StackPanel, SearchResultView> SearchViews = [];
    internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, Task<ImageSource?>> SearchBackdrops = new();

    internal sealed record SearchHero(Grid Root, StackPanel BestSection, StackPanel SongsSection, Border Card,
        Image Cover, Image Backdrop, Border Frame, TextBlock Title, TextBlock Subtitle, Image Play, CompactTrackRow[] Tracks)
    {
        /// <summary>Result currently bound to the featured card</summary>
        public LibraryItem? Item { get; set; }
        /// <summary>Image displayed behind the featured result</summary>
        public ImageSource? BackgroundArtwork { get; set; }
        /// <summary>Version used to reject stale background images</summary>
        public long ArtworkGeneration { get; set; }
        /// <summary>Version of the current featured result binding</summary>
        public long BindingGeneration { get; set; }
    }

    internal sealed record SearchResultView(StackPanel Root, StackPanel HeroHost, StackPanel Cards, TextBlock CardsTitle,
        TextBlock Heading, StackPanel LibraryTrackHost)
    {
        /// <summary>Search group currently presented by this view</summary>
        public SearchBlock? Block { get; set; }
        /// <summary>Optional grid for collection or profile results</summary>
        public ItemsControl? CardGrid { get; set; }
        /// <summary>Compact track presentation when selected by the block</summary>
        public CompactTrackRow? Track { get; set; }
        /// <summary>Featured result presentation for the top match</summary>
        public SearchHero? Hero { get; set; }
        /// <summary>Full library-style track row when required</summary>
        public LikedTrackRow? LibraryTrack { get; set; }
    }

    private DelegateTemplate<SearchBlock> SearchResultTemplate() => new DelegateTemplate<SearchBlock>(context =>
    {
        // A slot for a waveform may never show a compact track or card
        // grid. Build each expensive subtree on first use, then recycle it.
        var heroHost = new StackPanel().Vertical().IsVisible(false);
        var cardsTitle = new TextBlock().FontSize(22).Bold();
        var cards = new StackPanel().Vertical().Spacing(16).Margin(0, 0, 0, 24).Children(cardsTitle);
        var heading = new TextBlock().FontSize(22).Bold().Margin(0, 8, 0, 14);
        var libraryTrackHost = new StackPanel().Vertical().Margin(0, 0, 0, TrackRowLayout.Gap);
        var root = new StackPanel().Vertical().Children(heroHost, cards, heading, libraryTrackHost);
        var view = new SearchResultView(root, heroHost, cards, cardsTitle, heading, libraryTrackHost);
        SearchViews[root] = view;
        context.Register("root", root);
        return root;
    }, (_, block, _, context) =>
    {
        var view = SearchViews[context.Get<StackPanel>("root")]; view.Block = block;
        view.HeroHost.IsVisible = block.Kind == SearchBlockKind.Hero;
        view.Cards.IsVisible = block.Kind == SearchBlockKind.Cards;
        if (block.Kind == SearchBlockKind.Track && view.Track == null)
        {
            view.Track = Ui.Rows.CreateCompactTrackRow();
            view.Track.Root.Margin = new Thickness(-8, 0, -8, 0);
            view.Root.Insert(2, view.Track.Root);
        }
        if (view.Track is { } compact)
        {
            compact.Root.IsVisible = block.Kind == SearchBlockKind.Track;
            Ui.Rows.BindCompactTrackRow(compact, compact.Root.IsVisible ? block.Item?.Track : null);
        }
        view.Heading.IsVisible = block.Kind == SearchBlockKind.Heading;
        view.LibraryTrackHost.IsVisible = block.Kind == SearchBlockKind.LibraryTrack;
        if (block.Kind == SearchBlockKind.LibraryTrack && block.Item?.Track is { } libraryTrack)
        {
            if (view.LibraryTrack == null)
            {
                view.LibraryTrack = Ui.Rows.CreatePooledLibraryTrackRow();
                view.LibraryTrackHost.Children(view.LibraryTrack.Root);
            }
            Ui.Rows.BindLibraryTrackRow(view.LibraryTrack, libraryTrack);
        }
        else if (view.LibraryTrack != null) Ui.Rows.ClearLibraryTrackRow(view.LibraryTrack);
        if (block.Kind == SearchBlockKind.Hero)
        {
            if (view.Hero == null)
            {
                view.Hero = CreateSearchHero();
                view.HeroHost.Add(view.Hero.Root);
            }
            BindSearchHero(view.Hero, block);
            SetSearchHeroGeometry(view.Hero, SearchList.ActualWidth - SearchShadowGutter * 2);
        }
        else if (view.Hero != null) ClearSearchHero(view.Hero);
        view.CardsTitle.Text = block.Title; view.CardsTitle.IsVisible = block.Title.Length > 0;
        view.Heading.Text = block.Title;
        if (block.Kind == SearchBlockKind.Cards)
        {
            if (view.CardGrid == null)
            {
                view.CardGrid = Ui.Library.CreateCollectionGrid(true);
                view.Cards.Add(view.CardGrid);
            }
            view.CardGrid.Items(block.Items ?? [], item => item.Title);
            view.CardGrid.Height = Ui.LikesState.LikedArtworkSize + 90;
        }
        else if (view.CardGrid?.ItemsSource.Count > 0) view.CardGrid.Items(Array.Empty<LibraryItem>(), item => item.Title);
    }, (_, _, _, context) =>
    {
        var view = SearchViews[context.Get<StackPanel>("root")]; view.Block = null;
        if (view.Track != null) Ui.Rows.BindCompactTrackRow(view.Track, null);
        if (view.Hero != null) ClearSearchHero(view.Hero);
        if (view.LibraryTrack != null) Ui.Rows.ClearLibraryTrackRow(view.LibraryTrack);
        view.CardGrid?.Items(Array.Empty<LibraryItem>(), item => item.Title);
    });

    private SearchHero CreateSearchHero()
    {
        SearchHero hero = null!;
        var cover = new Image().Width(96).Height(96).StretchMode(Stretch.UniformToFill);
        var frame = new Border().Width(96).Height(96).CornerRadius(6).ClipToBounds().Child(Ui.Artwork.Covers.ArtworkLayer(cover));
        var title = new TextBlock().FontSize(24).Bold().MaxHeight(64).TextWrapping(TextWrapping.Wrap)
            .TextTrimming(TextTrimming.CharacterEllipsis);
        var subtitle = new TextBlock().FontSize(12).Foreground(Color.FromArgb(185, 255, 255, 255)).TextTrimming(TextTrimming.CharacterEllipsis);
        var play = Icons.View("play-solid", 22, TrackButtons.OnSurface).CenterHorizontal().CenterVertical();
        var backdrop = new Image().StretchMode(Stretch.UniformToFill);
        backdrop.ImageScaleQuality = ImageScaleQuality.HighQuality;
        backdrop.IsHitTestVisible = false;
        backdrop.Opacity = 0;
        backdrop.Transitions = [Transition.Create(UIElement.OpacityProperty, 240)];
        var hover = new Border().Background(Color.FromArgb(12, 255, 255, 255));
        hover.IsHitTestVisible = false; hover.Opacity = 0;
        hover.Transitions = [Transition.Create(UIElement.OpacityProperty, 180)];
        var action = (MaterialTrackButton)TrackButtons.Icon(play, () =>
        {
            if (hero.Item?.Track is { } track) Ui.Likes.SelectLibraryTrack(track);
            else if (hero.Item?.Playlist != null) Ui.Runtime.Run(() => Ui.Library.PlayLibraryCollectionAsync(hero.Item));
            else if (hero.Item is { } item) Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item));
        }, TrackButtons.Glass, 44);
        action.UseLightGlassFinish();
        var content = new Grid().Columns("*,44").Rows("*").Padding(20).Children(
            new StackPanel().Vertical().Spacing(12).Column(0).ColumnSpan(2).Children(frame, title, subtitle),
            action.Right().Bottom().Column(1));
        var card = new Border().Background(Color.FromRgb(29, 29, 29)).CornerRadius(12).Height(256).Padding(0).ClipToBounds()
            .Child(new Grid().Columns("*").Rows("*").Children(backdrop, hover, new ArtworkGlassSheen(12), content));
        var button = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0).Content(card);
        // Compensate the shadow's reserved space so the card keeps its existing alignment and size.
        var shadow = new ShadowDecorator().BlurRadius(14).OffsetY(5).ShadowColor(Color.FromArgb(72, 0, 0, 0))
            .CornerRadius(12).Margin(-14, -9, -14, -19).Child(button);
        var bestSection = new StackPanel().Vertical().Spacing(16).Children(
            new TextBlock().Text(UiText.Get("search.topResult")).FontSize(22).Bold(), shadow);
        var rows = Enumerable.Range(0, 4).Select(_ => Ui.Rows.CreateCompactTrackRow()).ToArray();
        var songsSection = new StackPanel().Vertical().Spacing(16).Margin(-8, 0, -8, 0).Children(
            new TextBlock().Text(UiText.Get("common.tracks")).FontSize(22).Bold().Margin(8, 0),
            new StackPanel().Vertical().Children(rows.Select(row => (Element)row.Root).ToArray()));
        var root = new Grid().Columns("*,1.5*").Rows("Auto").Spacing(28).Margin(0, 0, 0, 32)
            .Children(bestSection.Column(0), songsSection.Column(1));
        hero = new SearchHero(root, bestSection, songsSection, card, cover, backdrop, frame, title, subtitle, play, rows);
        Ui.RowState.Menu.Attach(button, () => hero.Item?.Track);
        card.SizeChanged += e => subtitle.MaxWidth = Math.Max(0, e.NewSize.Width - 96);
        button.Click += () =>
        {
            if (hero.Item is not { } item) return;
            if (item.Track is { } track) Ui.Runtime.Run(() => Ui.OpenTrackAsync(track));
            else Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item));
        };
        button.MouseEnter += _ => hover.Opacity = 1;
        button.MouseLeave += _ => hover.Opacity = 0;
        return hero;
    }

    private void BindSearchHero(SearchHero hero, SearchBlock block)
    {
        var item = block.Item!; hero.Item = item;
        var binding = ++hero.BindingGeneration;
        hero.Title.Text = item.Title;
        var kind = item.User != null ? UiText.Get("common.artist") : item.Track != null ? UiText.Get("collection.trackLabel.one") : item.IsAlbum ? UiText.Get("common.album") : UiText.Get("common.playlist");
        hero.Subtitle.Text = string.IsNullOrEmpty(item.Subtitle) ? kind : UiText.Compose($"{kind} · {item.Subtitle}");
        hero.Frame.CornerRadius = item.User != null ? 48 : 6;
        var artwork = item.ArtworkUrl ?? item.Track?.User?.AvatarUrl;
        var imageItem = item with { ArtworkUrl = artwork };
        Ui.Artwork.Covers.SetCollectionArtwork(hero.Cover, imageItem);
        SetSearchHeroBackdrop(hero, Ui.Artwork.Loader.CachedCollectionArtwork(imageItem));
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(imageItem);
            if (!Ui.Runtime.IsDisposed && hero.BindingGeneration == binding && hero.Item?.Key == item.Key)
            {
                Ui.Artwork.Covers.SetCollectionArtwork(hero.Cover, imageItem, source, finished: true);
                SetSearchHeroBackdrop(hero, source ?? Ui.Artwork.Loader.CachedCollectionArtwork(imageItem));
            }
        });
        for (var i = 0; i < hero.Tracks.Length; i++)
        {
            var track = block.Items?.ElementAtOrDefault(i)?.Track;
            hero.Tracks[i].Root.IsVisible = track != null;
            Ui.Rows.BindCompactTrackRow(hero.Tracks[i], track);
        }
        hero.SongsSection.IsVisible = block.Items?.Length > 0;
        RefreshSearchHeroPlayback(hero);
    }

    private void ClearSearchHero(SearchHero hero)
    {
        ++hero.BindingGeneration;
        hero.Item = null; Ui.Artwork.Covers.ClearCardArtwork(hero.Cover);
        SetSearchHeroBackdrop(hero, null);
        foreach (var row in hero.Tracks) Ui.Rows.BindCompactTrackRow(row, null);
    }

    private void SetSearchHeroBackdrop(SearchHero hero, ImageSource? source)
    {
        if (ReferenceEquals(hero.BackgroundArtwork, source)) return;
        hero.BackgroundArtwork = source;
        var generation = ++hero.ArtworkGeneration;
        hero.Backdrop.Opacity = 0;
        hero.Backdrop.Source = null;
        if (source == null) return;
        Ui.Runtime.Run(async () =>
        {
            var background = await SearchBackdrops.GetValue(source, artwork => Task.Run(() =>
            {
                try { return ArtworkBackdrop.Create(artwork); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
            }, Ui.Runtime.Lifetime.Token));
            if (Ui.Runtime.IsDisposed || hero.Item == null || hero.ArtworkGeneration != generation) return;
            hero.Backdrop.Source = background;
            hero.Backdrop.Opacity = background == null ? 0 : 1;
        });
    }

    private void RefreshSearchHeroPlayback(SearchHero hero) =>
        hero.Play.Source = Icons.Source(hero.Item?.Track is { } track
            ? Ui.PlaybackState.CurrentTrack?.Id == track.Id && Ui.PlaybackState.IsPlaying.Value ? "pause-solid" : "play-solid"
            : hero.Item?.Playlist != null ? Ui.Queue.State.Context?.Key == hero.Item.Key && Ui.PlaybackState.IsPlaying.Value ? "pause-solid" : "play-solid" : "arrow-right", TrackButtons.OnSurface);

    internal void RefreshSearchPlayback()
    {
        foreach (var row in Ui.RowState.CompactTrackRows) Ui.Rows.RefreshCompactTrackRow(row);
        foreach (var view in SearchViews.Values) if (view.Hero is { Item: not null } hero) RefreshSearchHeroPlayback(hero);
    }

    internal void UpdateSearchHeroGeometry(double width)
    {
        foreach (var view in SearchViews.Values) if (view.Hero is { } hero) SetSearchHeroGeometry(hero, width - SearchShadowGutter * 2);
    }

    private static void SetSearchHeroGeometry(SearchHero hero, double width)
    {
        var stacked = width is > 0 and < 700;
        hero.BestSection.MaxWidth = hero.SongsSection.IsVisible ? double.PositiveInfinity : 420;
        hero.BestSection.HorizontalAlignment = hero.SongsSection.IsVisible ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        hero.Root.Columns(stacked || !hero.SongsSection.IsVisible ? "*" : "*,1.5*").Rows(stacked ? "Auto,Auto" : "Auto");
        hero.BestSection.Column(0).Row(0);
        hero.SongsSection.Column(stacked ? 0 : 1).Row(stacked ? 1 : 0);
    }

    internal void ReleasePreviews()
    {
        Ui.SearchState.Query.Changed -= RefreshSearchLinkPreview;
        ClearSearchLink();
        ClearLinkPreviews();
    }
}
