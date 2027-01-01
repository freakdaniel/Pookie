using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class QueuePresentation
{
    internal string QueueOriginTitle { get; private set; } = UiText.Get("queue.heading");
    internal string QueueOriginKind { get; private set; } = UiText.Get("player.nowPlaying");

    internal void CaptureQueueOrigin(bool recent = false)
    {
        QueueOriginTitle = Ui.Navigation.CurrentPage.Value switch
        {
            Page.LibraryCollection => Ui.LibraryView.State.Title.Value,
            Page.Library or Page.LibraryTracks => recent ? UiText.Get("history.recentlyPlayed") : UiText.Get("library.likedTracks"),
            Page.LibraryHistory => UiText.Get("history.listening.heading"),
            Page.Search => UiText.Format("navigation.search.query", Ui.Navigation.History.Current.Route.Search ?? Ui.SearchState.Query.Value),
            Page.Feed => UiText.Get("header.feed"), Page.Home => UiText.Get("header.home"),
            _ => UiText.Get("queue.heading")
        };
        var collection = Ui.Navigation.History.Current.Route.Item;
        QueueOriginKind = Ui.Navigation.CurrentPage.Value switch
        {
            Page.LibraryCollection when collection?.User != null => UiText.Get("queue.source.artist"),
            Page.LibraryCollection when collection?.IsAlbum == true => UiText.Get("queue.source.fromAlbum"),
            Page.LibraryCollection => UiText.Get("queue.source.fromPlaylist"),
            Page.Search => UiText.Get("queue.source.search"),
            Page.Home => UiText.Get("queue.source.recommendations"),
            Page.Feed => UiText.Get("queue.source.feed"),
            Page.LibraryHistory => UiText.Get("queue.source.history"),
            _ => UiText.Get("queue.source.collection")
        };
    }
    internal readonly PlaybackQueue State;

    internal bool CheckPlaybackAccess(SoundCloudTrack track)
    {
        if (State.CanPlay(track)) return true;
        Ui.Navigation.Status.Value = UiText.Get("audio.stream.goPlusRequired");
        return false;
    }

    private readonly QueueContinuation queueContinuation = new();
    internal PlaybackQueueLoader QueueLoader = null!;
    private readonly PaginationItems popupQueueSource = new(LoadingRowStyle.Compact, item => ((QueueBlock)item).Key);
    internal readonly Dictionary<QueueRowMotion, QueueBlock?> PopupQueueBlocks = [];
    private readonly Dictionary<string, double> popupQueuePositions = [];

    internal QueueBlock[] PopupQueueData { get; private set; } = [];
    private HashSet<string> popupQueueEntering = [];

    internal QueueRowAnimation PopupQueueAnimation { get; private set; } = null!;
    private long popupQueueChangedAt;
    internal readonly ObservableValue<bool> RepeatActive = new(false), RepeatTrack = new(false);

    internal void InitializePlaybackQueue()
    {
        State.SetShuffle(Shuffle.Value);
        State.SetAutoContinue(Ui.Options.Preferences.AutoContinue);
        QueueLoader = Ui.PlaybackState.Controller.CreateLoader(State, RefreshQueue, GetQueueContinuationAsync);
        Shuffle.Changed += () => { State.SetShuffle(Shuffle.Value); RefreshQueue(); Ui.UpdateSystemMedia(); };
        RefreshRepeatState();
    }

    internal void SetQueue(SoundCloudTrack first, int? selectedIndex = null, bool refreshPresentation = true)
    {
        if (!State.CanPlay(first)) return;
        CaptureQueueOrigin();
        var route = Ui.Navigation.History.Current.Route;
        if (route.Page == Page.Track && route.Track?.Id == first.Id && route.OriginChart is { } origin)
        {
            Ui.SetChartQueue(origin.Chart, first, origin.Filter);
            return;
        }
        var filter = PagePlaybackFilter;
        var data = Ui.Navigation.CurrentPage.Value == Page.Track ? [first] :
            Ui.Navigation.CurrentPage.Value == Page.Search ? Ui.SearchState.Results?.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray() ?? [first] :
            Ui.Navigation.CurrentPage.Value == Page.LibraryCollection ? Ui.LibraryView.State.Collection?.Items.Where(item => item.Track != null).Select(item => item.Track!).ToArray() ?? [first] :
            Ui.Navigation.CurrentPage.Value == Page.LibraryTracks ? Ui.LikesState.Tracks.ToArray() :
            Ui.Navigation.CurrentPage.Value == Page.Library ? Ui.LibraryView.State.Likes?.Tracks ?? Ui.LikesState.Tracks.ToArray() : Ui.LikesState.Tracks.ToArray();
        var cursor = Ui.Navigation.CurrentPage.Value == Page.Track ? null : Ui.Navigation.CurrentPage.Value == Page.Search ? Ui.SearchState.Results?.NextHref : Ui.Navigation.CurrentPage.Value == Page.LibraryCollection ? Ui.LibraryView.State.Collection?.NextHref :
            Ui.Navigation.CurrentPage.Value == Page.LibraryTracks ? Ui.LikesState.NextHref :
            Ui.Navigation.CurrentPage.Value == Page.Library ? Ui.LibraryView.State.Likes?.NextHref ?? Ui.LikesState.NextHref : Ui.LikesState.NextHref;
        if (!data.Any(track => track.Id == first.Id)) data = [.. data, first];
        var key = Ui.Navigation.CurrentPage.Value == Page.Track ? $"track:{first.Id}" : Ui.Navigation.CurrentPage.Value == Page.Search ? Ui.GetSearchPlaybackKey() :
            route.Item?.Key ?? (Ui.Navigation.CurrentPage.Value is Page.Library or Page.LibraryTracks ? "likes" : Ui.Navigation.CurrentPage.Value.ToString());
        var kind = Ui.Navigation.CurrentPage.Value switch
        {
            Page.Library or Page.LibraryTracks => PlaybackContextKind.Likes,
            Page.LibraryCollection when route.Item?.User != null => PlaybackContextKind.Artist,
            Page.LibraryCollection when route.Item?.IsAlbum == true => PlaybackContextKind.Album,
            Page.LibraryCollection => PlaybackContextKind.Playlist,
            Page.Feed => PlaybackContextKind.Feed,
            Page.Home => PlaybackContextKind.Recommendations,
            Page.Search => PlaybackContextKind.Search,
            _ => PlaybackContextKind.Track
        };
        if (Ui.Navigation.CurrentPage.Value == Page.Track) { QueueOriginTitle = first.Title; QueueOriginKind = UiText.Get("queue.source.track"); }
        if (filter != null) { QueueOriginTitle = UiText.Compose($"{QueueOriginTitle} · «{filter}»"); QueueOriginKind = UiText.Get("queue.source.filtered"); }
        if (Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && selectedIndex is { } cardIndex && Ui.LibraryView.State.Collection != null)
            selectedIndex = Ui.LibraryView.State.Collection.Items.Take(cardIndex).Count(item => item.Track != null);
        StartQueueContext(new(key, QueueOriginTitle, QueueOriginKind, cursor, Kind: kind,
            ResourceUrn: Ui.Navigation.CurrentPage.Value == Page.LibraryCollection ? PlaybackContexts.HistoryUrn(route.Item) : null, Filter: filter),
            data, first, selectedIndex, refreshPresentation: refreshPresentation);
    }

    internal string? PagePlaybackFilter => TrackFilter.Normalize(Ui.Navigation.CurrentPage.Value switch
    {
        Page.LibraryTracks => Ui.LibraryView.State.LikesFilter,
        Page.LibraryCollection => Ui.LibraryView.State.CollectionFilter,
        _ => null
    });
    internal bool QueueMatchesPageFilter => string.Equals(State.Context?.Filter, PagePlaybackFilter, StringComparison.OrdinalIgnoreCase);

    internal void StartQueueContext(PlaybackContext context, SoundCloudTrack[] data, SoundCloudTrack first, int? selectedIndex = null,
        bool preserveManual = false, bool refreshPresentation = true)
    {
        if (!State.CanPlay(first)) return;
        var index = selectedIndex is { } position && position >= 0 && position < data.Length && data[position].Id == first.Id ? position :
            Array.FindIndex(data, track => ReferenceEquals(track, first));
        if (index < 0) index = Array.FindIndex(data, track => track.Id == first.Id);
        if (index < 0) { data = [.. data, first]; index = data.Length - 1; }
        State.StartContext(context, data, index, preserveManual);
        QueueLoader.ContextChanged();
        if (refreshPresentation) RefreshQueue();
    }

    internal PlaybackEntry SelectPlaybackTrack(SoundCloudTrack track)
    {
        if (State.Current?.Track.Id == track.Id) return State.Current;
        var entry = State.Snapshot.Upcoming.FirstOrDefault(item => item.Track.Id == track.Id);
        if (entry != null) return State.Select(entry.EntryId)!;
        // Direct selection outside the current source must never copy the page
        // that happens to be open while a stream is being prepared.
        StartQueueContext(new($"track:{track.Id}", track.Title, UiText.Get("queue.source.track")), [track], track);
        return State.Current!;
    }

    internal async Task PlayQueueEntryAsync(long entryId)
    {
        // The selected row is recycled when the queue advances. Keep focus in
        // its persistent card so focus-based dismissal does not close the queue.
        if (QueueOpen.Value)
            foreach (var menu in Ui.ShellControls.Menus.Entries.Where(menu => ReferenceEquals(menu.State, QueueOpen))) menu.Layer.Card.Focus();
        if (State.Current?.EntryId == entryId) { await Ui.ToggleAsync(); return; }
        var entry = State.Select(entryId);
        if (entry != null) await Ui.PlayAsync(entry.Track);
    }

    internal bool QueuePresentationPending { get; private set; }

    internal void RefreshQueue()
    {
        if (QueueList == null) return;
        var expanded = Ui.PlayerControls.Expanded;
        if (!QueueOpen.Value && (expanded is { IsOpen: true, Mode: PlayerPanel.Lyrics } ||
            OperatingSystem.IsLinux() && Ui.CollectionView.LibraryHoverSuspended && Ui.TrackScrollInMotion() && expanded?.Host?.IsVisible != true))
        {
            // The queue model and system controls stay current. Coalesce
            // selection and readiness updates while both queue views are hidden.
            QueuePresentationPending = true;
            Ui.UpdateSystemMedia();
            return;
        }
        QueuePresentationPending = false;
        var state = State.Snapshot;
        static QueueBlock TrackBlock(PlaybackEntry entry) => new($"entry:{entry.EntryId}", QueueBlockKind.Track, entry.Track, EntryId: entry.EntryId);
        var data = new List<QueueBlock>();
        if (state.Current is { } selected)
        {
            data.Add(new("now", QueueBlockKind.Upcoming, Title: UiText.Get("player.nowPlaying")));
            data.Add(TrackBlock(selected));
        }
        if (state.ManualUpcoming.Count > 0) data.Add(new("manual", QueueBlockKind.Upcoming, Title: UiText.Get("queue.addedByYou")));
        data.AddRange(state.ManualUpcoming.Select(TrackBlock));
        if (state.Forward.Count + state.ContextUpcoming.Count > 0)
            data.Add(new("next", QueueBlockKind.Context, Title: UiText.Get("common.next")));
        data.AddRange(state.Forward.Concat(state.ContextUpcoming).Select(TrackBlock));
        if (state.Recommendations.Count > 0)
        {
            data.Add(new("recommendations", QueueBlockKind.Context, Title: state.Context?.Kind == PlaybackContextKind.Radio ? UiText.Get("radio.upNext") : UiText.Get("queue.related.upNext")));
            data.AddRange(state.Recommendations.Select(TrackBlock));
        }
        RefreshPopupQueue(data.ToArray());
        QueueStatus.Value = UiText.Refresh(state.Context?.Title ?? UiText.Get("queue.heading"));
        Ui.PlayerControls.Expanded?.Queue.Refresh(State, QueueOriginTitle, QueueOriginKind); Ui.UpdateSystemMedia();
    }

    private void RefreshPopupQueue(QueueBlock[] data)
    {
        if (PopupQueueData.SequenceEqual(data)) return;
        if (PopupQueueData.Select(block => block.Key).SequenceEqual(data.Select(block => block.Key)))
        { PopupQueueData = data; popupQueueSource.SetData(data); return; }
        popupQueuePositions.Clear();
        if (QueueOpen.Value)
            foreach (var (row, block) in PopupQueueBlocks)
                if (block != null) popupQueuePositions[block.Key] = row.VisualY;
        PopupQueueAnimation.Begin(280);
        popupQueueEntering = data.Select(block => block.Key).Except(PopupQueueData.Select(block => block.Key)).ToHashSet();
        popupQueueChangedAt = Environment.TickCount64;
        PopupQueueData = data; popupQueueSource.SetData(data);
        foreach (var (row, block) in PopupQueueBlocks)
            if (block != null) RetargetPopupQueueRow(row, block);
    }

    private void RetargetPopupQueueRow(QueueRowMotion row, QueueBlock block) =>
        row.Retarget(popupQueuePositions.TryGetValue(block.Key, out var y) ? y : null,
            QueueOpen.Value &&
            Environment.TickCount64 - popupQueueChangedAt < 500 && popupQueueEntering.Contains(block.Key));

    internal async Task SkipAsync(int offset, bool naturalEnd = false, int unavailableSkips = 0)
    {
        if (State.Current == null && !State.Snapshot.CanNext) { await Ui.ToggleAsync(); return; }
        if (offset < 0)
        {
            if (Ui.PlayerControls.Progress.Value >= 3 && Ui.PlaybackState.AudioReady)
            {
                Ui.PlayerControls.Progress.Value = 0; Ui.FlushSeek(); return;
            }
            var previous = State.Previous();
            if (previous != null) await Ui.PlayAsync(previous.Track);
            return;
        }
        // Never wrap past an unloaded page. The loading token belongs to this
        // context and survives navigation away from its originating screen.
        var sourceVersion = State.SourceVersion;
        var selectionGeneration = Ui.PlaybackState.PlayGeneration;
        for (var attempt = 0; (attempt < 4 || State.Context?.Filter != null || State.Context?.Kind == PlaybackContextKind.Search) &&
            !State.Snapshot.Upcoming.Any() && State.Context?.NextHref != null; attempt++)
        {
            if (naturalEnd && State.Repeat == RepeatMode.Track) break;
            await QueueLoader.EnsureAheadAsync(force: true);
            if (Ui.Runtime.IsDisposed || sourceVersion != State.SourceVersion || selectionGeneration != Ui.PlaybackState.PlayGeneration) return;
        }
        for (var attempt = 0; attempt < 3 && !State.Snapshot.Upcoming.Any() &&
            State.Snapshot.CanLoadRecommendations && !(naturalEnd && State.Repeat == RepeatMode.Track); attempt++)
        {
            await QueueLoader.EnsureAheadAsync(force: true);
            if (Ui.Runtime.IsDisposed || sourceVersion != State.SourceVersion || selectionGeneration != Ui.PlaybackState.PlayGeneration) return;
        }
        var next = State.Next(naturalEnd);
        if (next != null) await Ui.PlayAsync(next.Track, unavailableSkips);
        else EndPlayback();
    }

    internal void EndPlayback()
    {
        Ui.PlaybackState.Controller.Stop(); Ui.CancelSeek(); Ui.Canvas.StopCanvas(); if (Ui.PlaybackState.AudioPlayer != null) Ui.Runtime.Run(Ui.PlaybackState.AudioPlayer.StopAsync);
        Ui.PlaybackState.IsPlaying.Value = Ui.PlaybackState.Loading.Value = false;
        Ui.PlaybackState.Presence?.Clear(); Ui.RefreshLikedPlayback(); RefreshQueue();
    }

    internal void CycleRepeat()
    {
        State.SetRepeat((RepeatMode)(((int)State.Repeat + 1) % 3));
        RefreshRepeatState(); RefreshQueue(); QueueLoader.PolicyChanged(); Ui.Options.ConfigurationTimer.Stop(); Ui.Options.ConfigurationTimer.Start();
        Ui.Runtime.Run(() => QueueLoader.EnsureAheadAsync());
    }

    internal void RefreshRepeatState()
    {
        RepeatActive.Value = State.Repeat != RepeatMode.Off;
        RepeatTrack.Value = State.Repeat == RepeatMode.Track;
    }

    internal FrameworkElement RepeatIcon(int size) => new Grid().Columns("*").Rows("*").Children(
        Icons.View("arrows-clockwise", size, Color.White).Center(),
        new TextBlock().Text("1").FontSize(8).Bold().Foreground(Color.White).Center().BindIsVisible(RepeatTrack));

    internal void EnqueueTrack(SoundCloudTrack track, bool next)
    {
        if (!CheckPlaybackAccess(track)) return;
        State.Enqueue(track, next); RefreshQueue();
        Ui.Runtime.Run(() => QueueLoader.EnsureAheadAsync());
    }

    private ItemsControl CreatePlaybackQueueList()
    {
        var result = new ItemsControl().ItemsLayout(new RowsLayout()).Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(16, 0, 16, 0));
        result.ItemsSource = popupQueueSource.View;
        PopupQueueAnimation = new QueueRowAnimation(result.InvalidateVisual);
        result.ItemTemplate = new DelegateTemplate<QueueBlock>(context =>
        {
            CompactTrackRow row = null!;
            row = Ui.CreateCompactTrackRow(_ => { if (row.EntryId is { } id) Ui.Runtime.Run(() => PlayQueueEntryAsync(id)); }, PlayerAppearance.SecondaryText, queueRow: true);
            Ui.RowState.Menu.Attach(row.Root, () => row.Track, () => row.EntryId);
            var heading = new TextBlock().FontSize(12).SemiBold().Foreground(ShellAppearance.Muted).Margin(8, 16, 8, 8);
            var motion = new QueueRowMotion(PopupQueueAnimation).Content(new Grid().Columns("*").Rows("Auto").Children(row.Root, heading));
            PopupQueueBlocks[motion] = null;
            context.Register("motion", motion);
            context.Register("row", row.Root); context.Register("heading", heading);
            return motion;
        }, (_, block, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            var motion = context.Get<QueueRowMotion>("motion"); PopupQueueBlocks[motion] = block;
            if (motion.RetainedKey != block.Key) RetargetPopupQueueRow(motion, block);
            motion.RetainedKey = block.Key;
            row.Root.IsVisible = block.Kind == QueueBlockKind.Track;
            row.EntryId = block.EntryId; Ui.BindCompactTrackRow(row, block.Track);
            var heading = context.Get<TextBlock>("heading");
            heading.Text = block.Title; heading.IsVisible = block.Kind != QueueBlockKind.Track;
            heading.Margin = new Thickness(8, block.Key == "now" ? 8 : 12, 8, 6);
        }, (_, _, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row"));
            PopupQueueBlocks[context.Get<QueueRowMotion>("motion")] = null;
            row.EntryId = null; Ui.BindCompactTrackRow(row, null);
        });
        return result;
    }
}
