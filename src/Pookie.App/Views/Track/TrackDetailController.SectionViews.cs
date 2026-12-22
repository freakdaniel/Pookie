using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackDetailController
{
    private ItemsControl trackSectionTrackList = null!, trackSectionCardList = null!;
    internal readonly Dictionary<Grid, LikedTrackRow> SectionRowPool = [];
    private readonly List<TrackSectionCardView> trackSectionCardPool = [];
    private int trackSectionColumns;
    internal double SectionCardWidth;

    internal sealed class TrackSectionCardRow(string key, LibraryItem[] items, int columns)
    {
        internal string Key = key;
        internal LibraryItem[] Items = items;
        internal int Columns = columns;
        /// <inheritdoc/>
        public override bool Equals(object? other) => other is TrackSectionCardRow row && row.Key == Key;
        /// <inheritdoc/>
        public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
    }
    private sealed class TrackSectionCardView(Grid root)
    {
        internal readonly Grid Root = root;
        internal readonly List<CollectionCardView> Cards = [];
        internal TrackSectionCardRow? Row;
        internal long Revision;
    }

    private ViewportItemsHost TrackSectionTracksView()
    {
        trackSectionTrackList = views.List().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = TrackRowLayout.Stride }).ItemPadding(new Thickness(0, 0, 0, TrackRowLayout.Gap))
            .Background(Color.Transparent).BorderThickness(0).Padding(0);
        trackSectionTrackList.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = views.CreateRow(); SectionRowPool.Add(row.Root, row);
            context.Register("row", row.Root); return row.Root;
        }, (_, track, _, context) =>
        {
            var row = SectionRowPool[context.Get<Grid>("row")];
            views.BindRow(row, track); if (!SectionRows.Contains(row)) SectionRows.Add(row);
        }, (_, _, _, context) =>
        {
            if (!SectionRowPool.TryGetValue(context.Get<Grid>("row"), out var row)) return;
            views.ClearRow(row); SectionRows.Remove(row);
        });
        return new ViewportItemsHost(trackSectionTrackList, () => Scroll.Bounds, shell.Wheel,
            delta => Scroll.SetScrollOffsets(0, Scroll.VerticalOffset + delta)).Initialize();
    }

    private ViewportItemsHost TrackSectionCardsView()
    {
        trackSectionCardList = views.List().Items(Array.Empty<TrackSectionCardRow>(), row => row.Key)
            .ItemsLayout(new RowsLayout { ItemHeight = 250 }).ItemPadding(new Thickness(0, 0, 0, 24))
            .Background(Color.Transparent).BorderThickness(0).Padding(0);
        trackSectionCardList.ItemTemplate = new DelegateTemplate<TrackSectionCardRow>(context =>
        {
            var view = new TrackSectionCardView(new Grid().Columns("*").Rows("*").Spacing(24));
            trackSectionCardPool.Add(view); context.Register("root", view.Root); return view.Root;
        }, (_, row, _, context) =>
        {
            var view = trackSectionCardPool.First(v => ReferenceEquals(v.Root, context.Get<Grid>("root")));
            ClearTrackSectionCards(view); view.Row = row; var revision = ++view.Revision;
            var generation = app.Navigation.Generation; var trackId = State!.Track.Id;
            view.Root.Columns(string.Join(',', Enumerable.Repeat("*", row.Columns)));
            for (var i = 0; i < row.Items.Length; i++)
            {
                if (i == view.Cards.Count)
                {
                    var created = views.Card();
                    created.Root.OnClick(() => { if (created.Item is { } item) app.Run(() => views.OpenItem(item)); });
                    view.Cards.Add(created); view.Root.Add(created.Root.Column(i));
                }
                var card = view.Cards[i]; var item = row.Items[i];
                card.Root.IsVisible = true; card.Item = item; card.SetArtist(item.User != null);
                card.Title.Text = item.Title; card.Author.Text = item.Subtitle; card.Playback.IsVisible = item.Playlist != null;
                app.Covers.SetCollectionArtwork(card.Cover, item); views.RefreshCard(card);
                app.Run(async () =>
                {
                    var source = await app.Artwork.GetCollectionArtworkAsync(item);
                    if (view.Revision == revision && ReferenceEquals(card.Item, item) && IsCurrent(trackId, generation))
                        app.Covers.SetCollectionArtwork(card.Cover, item, source, finished: true);
                });
            }
        }, (_, _, _, context) =>
        {
            var view = trackSectionCardPool.FirstOrDefault(v => ReferenceEquals(v.Root, context.Get<Grid>("root")));
            if (view != null) ClearTrackSectionCards(view);
        });
        return new ViewportItemsHost(trackSectionCardList, () => Scroll.Bounds, shell.Wheel,
            delta => Scroll.SetScrollOffsets(0, Scroll.VerticalOffset + delta), ConfigureTrackSectionCards, trailingGap: 24).Initialize();
    }

    private void ConfigureTrackSectionCards(double width)
    {
        var columns = Math.Clamp((int)((width + 24) / 194), 1, 6);
        var cover = Math.Max(0, (width - 24 * (columns - 1)) / columns);
        var items = State?.Sections.GetValueOrDefault(Section.Value)?.Items ?? [];
        trackSectionCardList.ItemsLayout = new RowsLayout { ItemHeight = cover + (items.Any(item => item.User != null) ? 53 : 48) + 24 };
        if (columns == trackSectionColumns && Math.Abs(cover - SectionCardWidth) < .1) return;
        trackSectionColumns = columns; SectionCardWidth = cover;
        if (State != null && Section.Value != TrackSection.Overview)
            SetTrackSectionCardItems(State.Sections.GetValueOrDefault(Section.Value)?.Items ?? []);
    }

    private void SetTrackSectionCardItems(LibraryItem[] items)
    {
        var rows = items.Where(item => item.Track == null).Chunk(Math.Max(1, trackSectionColumns))
            .Select(chunk => new TrackSectionCardRow(chunk[0].Key, chunk, Math.Max(1, trackSectionColumns))).ToArray();
        views.Cards(trackSectionCardList, rows,
            (a, b) => a is TrackSectionCardRow x && b is TrackSectionCardRow y && x.Columns == y.Columns && x.Items.SequenceEqual(y.Items));
    }

    private void ClearTrackSectionCards(TrackSectionCardView view)
    {
        view.Row = null; ++view.Revision;
        foreach (var card in view.Cards)
        { card.Item = null; card.Root.IsVisible = false; card.Playback.Reset(); app.Covers.ClearCardArtwork(card.Cover); }
    }

    internal IEnumerable<CollectionCardView> BoundTrackSectionCards => trackSectionCardPool.SelectMany(view => view.Cards).Where(card => card.Item != null);

    private void DisposeTrackSectionViews()
    {
        foreach (var row in SectionRowPool.Values) { views.ClearRow(row); row.ReleaseRenderingResources(); views.ForgetRow(row.Root); }
        SectionRowPool.Clear(); SectionRows.Clear();
        foreach (var view in trackSectionCardPool) ClearTrackSectionCards(view);
        trackSectionCardPool.Clear();
    }
}
