using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyNavigationAsync()
    {
        var fixtures = _likesState.Tracks.ToArray();
        var playing = _playbackState.CurrentTrack?.Id;
        var queue = _queue.State.Snapshot.Source.Select(entry => entry.Track.Id).ToArray();
        _pages.ResetNavigationHistory();
        _likes.ReplaceTracks(new(fixtures, null));
        if (_pages.BackButton.IsEnabled || _pages.ForwardButton.IsEnabled) throw new InvalidOperationException("Initial navigation arrows are enabled");
        await _navigation.PageCoordinator.OpenAsync(Page.Library);
        _likes.ShowLibraryTracks();
        _likes.LikedFilter.Text = "needle";
        _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        await _library.ShowLibrarySectionAsync(Page.LibraryPlaylists);
        var first = _library.LibraryPages["collections"].Items[0];
        var second = _library.LibraryPages["collections"].Items[1];
        await _library.OpenLibraryItemAsync(first);
        await _library.OpenLibraryItemAsync(second);
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_navigation.CurrentPage.Value != Page.LibraryCollection || _libraryView.State.Title.Value != first.Title)
            throw new InvalidOperationException("History confused two collections with the same page type");
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_navigation.CurrentPage.Value != Page.LibraryPlaylists || _library.CollectionGrid.ItemsSource.Count != 1)
            throw new InvalidOperationException("Back failed to restore the playlist tab");
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_navigation.CurrentPage.Value != Page.LibraryTracks || _likes.LikedFilter.Text != "needle" || _libraryView.State.LikesMode.Value != TrackViewMode.Waveform || _likes.LikedList.ItemsSource.Count != 1)
            throw new InvalidOperationException("Back lost the likes filter or view");
        await _navigation.PageCoordinator.MoveAsync(1);
        if (_navigation.CurrentPage.Value != Page.LibraryPlaylists || !_pages.BackButton.IsEnabled || !_pages.ForwardButton.IsEnabled)
            throw new InvalidOperationException("Forward did not restore the previous page");
        await _library.ShowLibrarySectionAsync(Page.LibraryFollowing);
        if (_pages.CanGoForward.Value || _pages.ForwardButton.IsEnabled) throw new InvalidOperationException("A new route kept the abandoned forward branch");
        var count = _navigation.NavigationHistory.Count;
        await _library.ShowLibrarySectionAsync(Page.LibraryFollowing);
        if (_navigation.NavigationHistory.Count != count) throw new InvalidOperationException("Repeated navigation created a duplicate entry");
        await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Values.Any(card => card.Item.User != null && card.Frame.ActualWidth > 100));
        var artist = _libraryView.CollectionCards.Values.First(card => card.Item.User != null && card.Frame.ActualWidth > 100);
        var nameCenter = artist.Title.Bounds.X + artist.Title.Bounds.Width / 2;
        var coverCenter = artist.Frame.Bounds.X + artist.Frame.Bounds.Width / 2;
        var body = (StackPanel)artist.Title.Parent!;
        var subtitle = (StackPanel)body.Children[2];
        if (artist.Title.TextAlignment != TextAlignment.Center || Math.Abs(nameCenter - coverCenter) > 1 ||
            Math.Abs(subtitle.Bounds.X + subtitle.Bounds.Width / 2 - coverCenter) > 1 ||
            !subtitle.Children.OfType<Image>().Single().IsVisible || Math.Abs(artist.Frame.CornerRadius - artist.Frame.ActualWidth / 2) > 1)
            throw new InvalidOperationException("Artist captions, followers icon or circular artwork are not centered");
        CaptureUiPreview("artists");
        await _library.ShowLibrarySectionAsync(Page.LibraryAlbums);
        await WaitForLikedLayoutAsync(() => _libraryView.CollectionCards.Values.Any(card => card.Item.IsAlbum && card.Frame.ActualWidth > 100));
        var album = _libraryView.CollectionCards.Values.First(card => card.Item.IsAlbum && card.Frame.ActualWidth > 100);
        if (album.Title.TextAlignment != TextAlignment.Left || ((StackPanel)((StackPanel)album.Title.Parent!).Children[2]).Children.OfType<Image>().Single().IsVisible)
            throw new InvalidOperationException("Recycled artist captions leaked into album cards");

        _likes.ShowLibraryTracks(); _likes.LikedFilter.Text = ""; _libraryView.State.LikesMode.Value = TrackViewMode.Waveform;
        await WaitForLikedLayoutAsync(() => _pages.NavigationScroll() != null &&
            _rowState.LikedRows.Values.Count(row => row.Track != null && row.Root.ActualWidth > 100) > 2);
        var likesScroll = _pages.NavigationScroll()!;
        likesScroll.SetScrollOffsets(0, 320);
        await Task.Delay(80, _runtime.Lifetime.Token);
        var savedOffset = likesScroll.VerticalOffset;
        if (savedOffset < 300) throw new InvalidOperationException("History scroll fixture did not scroll the likes list");
        await _navigation.PageCoordinator.OpenAsync(Page.Feed);
        await _navigation.PageCoordinator.MoveAsync(-1);
        await Task.Delay(80, _runtime.Lifetime.Token);
        if (Math.Abs(_pages.NavigationScroll()!.VerticalOffset - savedOffset) > 1)
            throw new InvalidOperationException("Back lost the likes scroll position");

        // Search fixtures use the navigation boundary with distinct query/result pairs, without remote reads.
        async Task SearchFixture(string search, SoundCloudTrack track) => await _navigation.PageCoordinator.LoadAsync(new(Page.Home, Search: search), _ =>
        {
            _searchState.Query.Value = search; _navigation.Eyebrow.Value = "ПОИСК"; _navigation.Heading.Value = "Результаты поиска";
            _likes.ReplaceTracks(new([track], null));
            return Task.CompletedTask;
        });
        await SearchFixture("ambient", fixtures[0]);
        await SearchFixture("electronic", fixtures[1]);
        await _navigation.PageCoordinator.MoveAsync(-1);
        if (_navigation.CurrentPage.Value != Page.Home || _searchState.Query.Value != "ambient" || _likesState.Tracks.Single().Id != fixtures[0].Id)
            throw new InvalidOperationException("Search history restored a different query or result set");
        await _navigation.PageCoordinator.MoveAsync(1);
        if (_searchState.Query.Value != "electronic" || _likesState.Tracks.Single().Id != fixtures[1].Id)
            throw new InvalidOperationException("Search forward history lost its query/results");
        var gate = new TaskCompletionSource();
        var delayed = _navigation.PageCoordinator.LoadAsync(new(Page.Feed), async _ => { _pages.BeginLoad(); await gate.Task; throw new IOException("Obsolete page error"); });
        await _navigation.PageCoordinator.MoveAsync(-1);
        gate.SetResult(); await delayed;
        if (_navigation.CurrentPage.Value != Page.Home || _searchState.Query.Value != "electronic" || _likesState.Tracks.Single().Id != fixtures[1].Id)
            throw new InvalidOperationException("Late page response changed the restored route");
        await _navigation.PageCoordinator.MoveAsync(1);
        if (_navigation.CurrentPage.Value != Page.Feed || _navigation.NavigationHistory[_pages.NavigationIndex].Pending)
            throw new InvalidOperationException("Incomplete page could not be reopened from history");
        if (_playbackState.CurrentTrack?.Id != playing || !queue.SequenceEqual(_queue.State.Snapshot.Source.Select(entry => entry.Track.Id)))
            throw new InvalidOperationException("Navigation history changed playback or the queue");
        _pages.ResetNavigationHistory();
        if (_navigation.NavigationHistory.Count != 1 || _pages.CanGoBack.Value || _pages.CanGoForward.Value || _likesState.Tracks.Count != 0)
            throw new InvalidOperationException("Account reset left private history accessible");
        Console.WriteLine("UI_NAVIGATION_OK: back/forward, collection identity, likes filter/view/scroll, search queries/results, forward branching, duplicate suppression, late replies, unfinished routes, account reset and unchanged playback");
        Console.WriteLine("UI_ARTISTS_OK: centered captions and followers icon, circular artwork and isolated playlist/album styling");
    }
}
