using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class HomePresentation
{
    private const int ChartColumnSize = 5;

    private const int ChartRowHeight = 64;

    private const int ChartRowSpacing = 4;

    private const string AllGenresSuffix = ":trending-by-genre:all-genres";

    private LibraryItem[] homeChartGenres = [];
    private readonly Dictionary<string, (CollectionDetail Detail, long Revision)> homeChartCache = new(StringComparer.Ordinal);
    private long homeChartRevision;
    internal readonly List<CompactTrackRow> HomeChartRows = [];
    private LibraryItem? homeChartGenre;

    internal CollectionDetail? HomeChartDetail { get; private set; }

    internal CancellationTokenSource? HomeChartRequest { get; private set; }

    internal StackPanel HomeChart { get; private set; } = null!;

    internal StackPanel HomeChartGenreSlot { get; private set; } = null!;
    internal StackPanel HomeChartLeft { get; private set; } = null!;
    internal StackPanel HomeChartRight { get; private set; } = null!;

    internal Grid HomeChartColumns { get; private set; } = null!;

    internal LibraryLoadingView HomeChartLeftLoading { get; private set; } = null!;
    internal LibraryLoadingView HomeChartRightLoading { get; private set; } = null!;

    internal TextBlock HomeChartStatus { get; private set; } = null!;

    internal Button HomeChartOpen { get; private set; } = null!;
    internal Button HomeChartRetry { get; private set; } = null!;

    internal bool HomeChartFailed { get; private set; }
    internal bool HomeChartWide { get; private set; } = true;

    private FrameworkElement HomeChartView()
    {
        HomeChartGenreSlot = new StackPanel().Vertical();
        HomeChartOpen = TrackButtons.Action(new TextBlock().Text(UiText.Get("home.shelf.seeAll")).FontSize(13).SemiBold(),
            () => { if (homeChartGenre is { } genre) Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(genre)); }, TrackButtons.Text, 40);
        HomeChartRetry = TrackButtons.Action(new TextBlock().Text(UiText.Get("common.retry")).FontSize(13),
            () => { HomeChartFailed = false; LoadHomeChart(); }, TrackButtons.Text, 32).Left().IsVisible(false);
        HomeChartStatus = new TextBlock().FontSize(14).Foreground(ShellAppearance.Muted).Margin(4, 10).IsVisible(false);
        HomeChartLeft = new StackPanel().Vertical().Spacing(ChartRowSpacing);
        HomeChartRight = new StackPanel().Vertical().Spacing(ChartRowSpacing);
        HomeChartLeftLoading = Ui.Library.CreateLibraryLoadingView(HomeChartLeft, preview: true);
        HomeChartRightLoading = Ui.Library.CreateLibraryLoadingView(HomeChartRight, preview: true);
        foreach (var loading in new[] { HomeChartLeftLoading, HomeChartRightLoading })
        {
            loading.Skeleton.ConfigureLoadingRow(44, 1, LoadingRowStyle.Compact);
            loading.Skeleton.PreviewItems = ChartColumnSize;
            loading.Skeleton.CompactRowSpacing = ChartRowSpacing;
            loading.Skeleton.Height = double.NaN;
        }
        HomeChartColumns = new Grid().Columns("*,*").Rows("Auto").Spacing(24)
            .Children(HomeChartLeftLoading.Root, HomeChartRightLoading.Root.Column(1));
        HomeChartColumns.SizeChanged += e =>
        {
            var wide = e.NewSize.Width >= 720;
            if (wide == HomeChartWide) return;
            HomeChartWide = wide;
            HomeChartColumns.Columns(wide ? "*,*" : "*").Rows(wide ? "Auto" : "Auto,Auto").Spacing(wide ? 24 : 4);
            HomeChartRightLoading.Root.Column(wide ? 1 : 0).Row(wide ? 0 : 1);
            ReserveHomeChartRows();
        };
        var heading = new Grid().Columns("*,Auto,Auto").Rows("Auto").Spacing(10).Children(
            new StackPanel().Vertical().Spacing(4).CenterVertical().Children(
                new TextBlock().Text(UiText.Get("home.trending")).FontSize(22).Bold(),
                new TextBlock().Text(UiText.Get("home.popularTracks")).FontSize(13).Foreground(ShellAppearance.Muted)
                    .TextTrimming(TextTrimming.CharacterEllipsis)),
            HomeChartGenreSlot.Column(1).CenterVertical(), HomeChartOpen.Column(2).CenterVertical());
        Ui.Navigation.CurrentPage.Changed += () => { if (Ui.Navigation.CurrentPage.Value != Page.Home) CancelHomeChartRequest(); };
        var body = new Grid().Columns("*").Rows("Auto").Children(HomeChartColumns,
            new StackPanel().Vertical().Top().Children(HomeChartStatus, HomeChartRetry));
        return HomeChart = new StackPanel().Vertical().Spacing(16).Children(heading, body).IsVisible(false);
    }

    private static string HomeChartGenreName(LibraryItem item) =>
        item.Playlist?.Urn.EndsWith(AllGenresSuffix, StringComparison.Ordinal) == true ? UiText.Get("home.genres.all") : item.Title;

    private void RenderHomeChart(LibraryItem[] genres, bool refresh)
    {
        if (refresh)
        {
            // Previously viewed genres stay available until their next response.
            homeChartRevision++;
            HomeChartFailed = false;
        }
        var choicesChanged = !ReferenceEquals(homeChartGenres, genres) &&
            !homeChartGenres.Select(item => (item.Key, Name: HomeChartGenreName(item)))
                .SequenceEqual(genres.Select(item => (item.Key, Name: HomeChartGenreName(item))));
        homeChartGenres = genres;
        if (choicesChanged)
        {
            var previous = homeChartGenre?.Key;
            HomeChartGenreSlot.Clear();
            var selected = Array.FindIndex(genres, item => item.Key == previous);
            if (selected < 0) selected = Array.FindIndex(genres, item => item.Playlist?.Urn.EndsWith(AllGenresSuffix, StringComparison.Ordinal) == true);
            if (selected < 0 && genres.Length > 0) selected = 0;
            if (selected >= 0)
            {
                var picker = new MaterialSelect(genres.Select(HomeChartGenreName).ToArray(), () => Ui.Options.Preferences.SmoothScrolling)
                    .Width(196).Height(40).FontSize(14);
                picker.SelectedIndex = selected;
                picker.SelectionChanged += index =>
                {
                    if (index < 0 || index >= homeChartGenres.Length) return;
                    SelectHomeChart(homeChartGenres[index]);
                    LoadHomeChart();
                };
                HomeChartGenreSlot.Add(picker);
            }
            SelectHomeChart(selected < 0 ? null : genres[selected]);
        }
        else if (homeChartGenre is { } currentGenre)
            homeChartGenre = genres.First(item => item.Key == currentGenre.Key);
        HomeChart.IsVisible = genres.Length > 0 || HomePending.Contains("trends");
        LoadHomeChart();
        RefreshHomeChartLoading();
    }

    private void SelectHomeChart(LibraryItem? genre)
    {
        if (homeChartGenre?.Key == genre?.Key) { homeChartGenre = genre; return; }
        CancelHomeChartRequest();
        homeChartGenre = genre;
        HomeChartFailed = false;
        SetHomeChartDetail(genre == null ? null : homeChartCache.GetValueOrDefault(genre.Key).Detail);
    }

    private void LoadHomeChart()
    {
        if (Ui.Runtime.IsDisposed || Ui.Navigation.CurrentPage.Value != Page.Home || homeChartGenre is not { } genre || Ui.Runtime.Api.Session is not { } session ||
            HomeChartRequest != null || HomeChartFailed) return;
        if (homeChartCache.TryGetValue(genre.Key, out var cached) && cached.Revision == homeChartRevision) return;
        var request = HomeChartRequest = CancellationTokenSource.CreateLinkedTokenSource(Ui.Runtime.Lifetime.Token);
        var token = request.Token;
        if (HomeChartDetail == null) SetHomeChartStatus("");
        RefreshHomeChartLoading();
        Ui.Runtime.Run(async () =>
        {
            try
            {
                var detail = await Ui.Runtime.Api.GetCollectionDetailAsync(genre, token);
                if (token.IsCancellationRequested || Ui.Runtime.IsDisposed || Ui.Runtime.Api.Session != session ||
                    homeChartGenre?.Key != genre.Key || !ReferenceEquals(HomeChartRequest, request)) return;
                homeChartCache[genre.Key] = (detail, homeChartRevision);
                SetHomeChartDetail(detail);
            }
            catch (Exception error) when (!token.IsCancellationRequested && Ui.Runtime.Api.Session == session &&
                error is SoundCloudException { StatusCode: not 401 } or HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            {
                HomeChartFailed = true;
                RefreshHomeChartLoading();
                if (HomeChartDetail == null) SetHomeChartStatus(UiText.Get("chart.loadFailed"));
            }
            finally
            {
                if (ReferenceEquals(HomeChartRequest, request)) { HomeChartRequest = null; request.Dispose(); }
            }
        });
    }

    private void ResetHomeChartCache()
    {
        CancelHomeChartRequest();
        homeChartCache.Clear();
        HomeChartFailed = false;
        if (HomeChartDetail != null) SetHomeChartDetail(null);
    }

    internal void CancelHomeChartRequest()
    {
        if (HomeChartRequest is { } request)
        {
            HomeChartRequest = null;
            request.Cancel();
            request.Dispose();
        }
        RefreshHomeChartLoading();
    }

    private void SetHomeChartStatus(string text)
    {
        HomeChartStatus.Text = text;
        HomeChartStatus.IsVisible = text.Length > 0;
        HomeChartRetry.IsVisible = HomeChartFailed;
    }

    internal void SetHomeChartDetail(CollectionDetail? detail)
    {
        var animate = Ui.Navigation.CurrentPage.Value == Page.Home && detail != null && HomeChartDetail?.Item.Key == detail.Item.Key &&
            HomeChartRows.Count > 0 && HomeChartColumns.Bounds.Bottom > HomeScroll.Bounds.Y &&
            HomeChartColumns.Bounds.Y < HomeScroll.Bounds.Bottom;
        HomeChartDetail = detail;
        var tracks = detail?.Tracks.Tracks.DistinctBy(track => track.Id).Take(ChartColumnSize * 2).ToArray() ?? [];
        var wanted = tracks.Select(track => track.Id).ToHashSet();
        var previous = HomeChartRows.Select((row, rank) => (Row: row, Rank: rank)).ToDictionary(entry => entry.Row.Track!.Id);
        var focused = Ui.Runtime.Window.FocusManager.FocusedElement;
        var keyboardFocus = focused is Control control && KeyboardFocusFeedback.IsVisible(control);
        foreach (var row in HomeChartRows)
        {
            if (wanted.Contains(row.Track!.Id)) continue;
            var motion = (LibraryItemMotion)row.Root.LogicalParent!;
            Ui.Rows.BindCompactTrackRow(row, null);
            Ui.RowState.CompactTrackRows.Remove(row);
            ((StackPanel)motion.LogicalParent!).Remove(motion);
            motion.Dispose();
        }
        HomeChartRows.Clear();
        SetHomeChartStatus(detail != null && tracks.Length == 0 ? UiText.Get("chart.tracks.empty") : "");
        for (var index = 0; index < tracks.Length; index++)
        {
            var track = tracks[index];
            var retained = previous.TryGetValue(track.Id, out var old);
            var row = retained ? old.Row : Ui.Rows.CreateCompactTrackRow(item => Ui.Runtime.Run(() => PlayHomeChartTrackAsync(item)));
            if (!retained && OperatingSystem.IsLinux()) row.Root.CacheMode = new BitmapCache();
            var motion = retained ? (LibraryItemMotion)row.Root.LogicalParent! : new LibraryItemMotion().Content(row.Root);
            var column = index < ChartColumnSize ? HomeChartLeft : HomeChartRight;
            var slot = index % ChartColumnSize;
            if (animate && (!retained || old.Rank != index))
                motion.Retarget(retained ? motion.PaintedPosition : null, appear: !retained, afterArrange: true);
            if (slot >= column.Children.Count || !ReferenceEquals(column.Children[slot], motion))
                column.Insert(slot, motion);
            if (!Equals(row.Track, track))
            {
                Ui.Rows.BindCompactTrackRow(row, track);
                row.PlaybackButton.IsEnabled = IsChartTrack(track);
            }
            HomeChartRows.Add(row);
        }
        if (focused?.FindVisualRoot() == Ui.Runtime.Window && Ui.Runtime.Window.FocusManager.FocusedElement == null)
        {
            var offset = Ui.ShellControls.ShellScroll.VerticalOffset;
            KeyboardFocusFeedback.Restore(focused, keyboardFocus);
            if (Ui.ShellControls.ShellScroll.VerticalOffset != offset) Ui.ShellControls.ShellScroll.SetScrollOffsets(0, offset);
        }
        RefreshHomeChartLoading();
    }

    private void RefreshHomeChartLoading()
    {
        var loading = !Ui.Runtime.IsDisposed && Ui.Navigation.CurrentPage.Value == Page.Home && !HomeChartFailed && HomeChartDetail == null &&
            (homeChartGenre != null || HomePending.Contains("trends"));
        HomeChartLeftLoading.SetLoading(loading);
        HomeChartRightLoading.SetLoading(loading);
        ReserveHomeChartRows();
    }

    private void ReserveHomeChartRows()
    {
        var rows = HomeChartWide ? ChartColumnSize : ChartColumnSize * 2;
        // Keep the chart header under the pointer while the next genre loads.
        HomeChartColumns.MinHeight = HomeChartLeftLoading.Loading
            ? rows * (ChartRowHeight + ChartRowSpacing) - ChartRowSpacing : 0;
    }

    // Chart metadata describes the listing's connection. Only playback resolves the actual stream.
    private static bool IsChartTrack(SoundCloudTrack track) => track.Id > 0 && !string.IsNullOrWhiteSpace(track.Title);

    internal void SetChartQueue(CollectionDetail chart, SoundCloudTrack track, string? filter = null)
    {
        Ui.Queue.StartQueueContext(new(chart.Item.Key, chart.Item.Title, UiText.Get("home.chart.title"), chart.Tracks.NextHref,
            Kind: PlaybackContextKind.Playlist, ResourceUrn: PlaybackContexts.HistoryUrn(chart.Item), Filter: filter),
            chart.Tracks.Tracks.Where(IsChartTrack).ToArray(), track, preserveManual: true);
    }

    private async Task PlayHomeChartTrackAsync(SoundCloudTrack track)
    {
        if (HomeChartDetail is not { } chart || !IsChartTrack(track)) return;
        if (Ui.Likes.IsCurrentTrack(track)) { await Ui.Playback.ToggleAsync(); return; }
        SetChartQueue(chart, track);
        await Ui.Playback.PlayAsync(track, queueAdvance: true);
    }
}
