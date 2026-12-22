using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Home;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class HomePresentation
{
    internal sealed record HomeSection(string Key, StackPanel Root, ItemsControl? Cards, HomeShelf? Shelf, LibraryLoadingView Loading, TextBlock Caption, TextBlock Error)
    {
        internal LibraryItem[] BoundItems { get; set; } = [];
    }
    internal readonly List<HomeSection> HomeSections = [];

    internal HomeController HomeController { get; private set; } = null!;
    internal IReadOnlySet<string> HomePending => HomeController.Pending;
    internal IReadOnlySet<string> HomeErrors => HomeController.Errors;
    internal HomeContent? HomeContent => HomeController.Content;
    internal WebSession? HomeSession => HomeController.Session;

    internal ScrollViewer HomeScroll { get; private set; } = null!;

    internal FrameworkElement HomeShortcuts { get; private set; } = null!;

    internal StackPanel HomeGenres { get; private set; } = null!;

    internal Button HomeBuzzingRetry { get; private set; } = null!;

    internal FrameworkElement HomePageView()
    {
        HomeSection Section(string key, string title, string? caption = null, Action? open = null)
        {
            var shelf = caption == null ? new HomeShelf(item => CreateHomeShelfCard(item), Ui.Artwork.Covers.StopCardArtwork) : null;
            var cards = shelf == null ? Ui.Library.CreateCollectionGrid(preview: true, compactRows: true) : null;
            var loading = Ui.Library.CreateLibraryLoadingView(shelf?.Root ?? (FrameworkElement)cards!, preview: true);
            loading.Skeleton.PreviewItems = shelf != null ? 4 : 6;
            if (cards != null)
            {
                loading.Skeleton.PreviewCardFooter = LibraryCards.CompactCardFooter;
                loading.Skeleton.PreviewCardRowGap = LibraryCards.CompactCardRowGap;
            }
            var description = new TextBlock().Text(caption ?? "").FontSize(13).Foreground(ShellAppearance.Muted)
                .TextTrimming(TextTrimming.CharacterEllipsis).IsVisible(caption != null);
            var error = new TextBlock().Text(UiText.Get("home.shelf.loadFailed"))
                .FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).IsVisible(false);
            FrameworkElement heading = open == null ? new TextBlock().Text(title).FontSize(22).Bold() : LibraryPresentation.SectionHeader(title, open);
            var root = new StackPanel().Vertical().Spacing(16).Children(
                new StackPanel().Vertical().Spacing(4).Children(heading, description), loading.Root, error);
            var section = new HomeSection(key, root, cards, shelf, loading, description, error);
            HomeSections.Add(section); return section;
        }
        var recommendations = Section("recommendations", UiText.Get("home.discoveries"), UiText.Get("mixes.personalized.description"));
        var madeForYou = Section("made-for-you", UiText.Get("home.madeForYou"));
        var releases = Section("releases", UiText.Get("feed.newFromFollowing"), UiText.Get("home.releases.description"), () => Ui.Runtime.Run(() => Ui.Navigation.PageCoordinator.OpenAsync(Page.Feed)));
        var buzzing = Section("buzzing", UiText.Get("home.trending.heading"));
        buzzing.Error.Text = UiText.Get("library.playlists.loadFailed");
        HomeBuzzingRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("home.collections.reload")),
            () => Ui.Runtime.Run(() => NavigateHomeAsync(force: true)), TrackButtons.Text, 36).Left().IsVisible(false);
        buzzing.Root.Add(HomeBuzzingRetry);
        var genres = new StackPanel().Horizontal().Spacing(8);
        foreach (var (label, term) in new[] { (UiText.Get("genre.hipHop"), "Hip Hop"), (UiText.Get("genre.electronic"), "Electronic"), (UiText.Get("genre.indie"), "Indie"), ("R&B", "R&B") })
            genres.Add(TrackButtons.Action(new TextBlock().Text(label).SemiBold(), () =>
            {
                Ui.SearchState.Query.Value = term;
                Ui.Runtime.Run(() => Ui.Search.SearchAsync(SearchSection.Playlists));
            }, TrackButtons.Tonal, 36));
        HomeGenres = new StackPanel().Vertical().Spacing(12).Children(
            new TextBlock().Text(UiText.Get("search.playlists.byGenre")).FontSize(22).Bold(), genres);
        HomeShortcuts = HomeShortcutsView();
        HomeScroll = new ScrollViewer().Background(Color.Transparent).BorderThickness(0).Padding(0).Content(
            new StackPanel().Vertical().Spacing(28).Padding(0, 8, 0, 24).Children(HomeMixCarouselView(),
                buzzing.Root, HomeGenres, HomeShortcuts,
                HomeChartView(), recommendations.Root, madeForYou.Root, releases.Root));
        RenderHome(); return HomeScroll;
    }

    internal LibraryItem[] HomeItems(string key) => HomeController.Items(key);

    internal void BindHomeSectionItems(HomeSection section)
    {
        var items = HomeItems(section.Key);
        if (section.Key == "recommendations")
        {
            section.Loading.Skeleton.PreviewItems = Ui.LikesState.LibraryColumns;
            if (items.Length > Ui.LikesState.LibraryColumns) items = items[..Ui.LikesState.LibraryColumns];
        }
        if (!section.BoundItems.SequenceEqual(items))
        {
            section.BoundItems = items;
            section.Cards?.Items(items, item => item.Key);
            section.Shelf?.SetItems(items);
        }
        if (section.Cards is { } cards) Ui.Library.SetCollectionPreviewHeight(cards, compactRows: true);
    }

    private void RenderHome(bool refreshChart = false)
    {
        if (HomeScroll == null) return;
        RenderHomeMixCarousel(HomeItems("mixes"));
        RenderHomeChart(HomeItems("trends"), refreshChart);
        foreach (var section in HomeSections)
        {
            BindHomeSectionItems(section);
            var hasItems = section.BoundItems.Length > 0;
            section.Loading.SetLoading(!hasItems && HomePending.Contains(section.Key));
            section.Error.IsVisible = !hasItems && HomeErrors.Contains(section.Key) && !HomePending.Contains(section.Key);
            section.Loading.Root.IsVisible = hasItems || HomePending.Contains(section.Key);
            section.Root.IsVisible = hasItems || HomePending.Contains(section.Key) || section.Error.IsVisible;
            if (section.Key == "recommendations") section.Caption.Text = HomeContent?.Seeds.Length > 0
                ? UiText.Compose($"{UiText.Get("track.related.similarPrefix")}{UiText.Join(UiText.Get("common.conjunctionAnd"), HomeContent.Seeds.Select(title => "«" + title + "»"))}")
                : UiText.Get("mixes.personalized.description");
        }
        RefreshHomeShortcuts();
        HomeGenres.IsVisible = HomeContent?.Buzzing != null && HomeItems("trends").Length == 0;
        HomeBuzzingRetry.IsVisible = HomeErrors.Contains("buzzing") && !HomePending.Contains("buzzing");
    }

    internal void RefreshCachedHome()
    {
        HomeController.RefreshRecent();
        RenderHome();
    }

    internal void ResetHomeLoading()
    {
        HomeController.Leave();
        foreach (var section in HomeSections) section.Loading.SetLoading(false);
        RenderHome();
    }

    internal void ClearHome()
    {
        ++homeAccountGeneration;
        HomeController.Clear();
        ResetHomeChartCache();
        RenderHome();
    }

    internal async Task PlayHomeTrackAsync(SoundCloudTrack track, Button card)
    {
        if (Ui.PlaybackState.CurrentTrack?.Id == track.Id) { await Ui.Playback.ToggleAsync(); return; }
        var section = HomeSections.FirstOrDefault(section => section.Cards?.IsAncestorOf(card) == true);
        var data = HomeItems(section?.Key ?? "").Select(item => item.Track).OfType<SoundCloudTrack>().ToArray();
        if (section == null || data.Length == 0) { Ui.Likes.SelectLibraryTrack(track); return; }
        Ui.Queue.StartQueueContext(new("home:" + section.Key, section.Key switch
        { "releases" => UiText.Get("feed.newFromFollowing"), _ => UiText.Get("home.forYou") },
            UiText.Get("queue.source.home"), Kind: PlaybackContextKind.Recommendations), data, track);
        await Ui.Playback.PlayAsync(track);
    }
}
