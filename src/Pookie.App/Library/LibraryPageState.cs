using Aprillz.MewUI;
using Pookie.App.Playback;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed record LibrarySnapshot(LibraryPage? Collection, string Source, string Title, string Status,
    bool Retry, string LikesFilter, string CollectionFilter);

internal sealed record CollectionTrackEntry(SoundCloudTrack Track, int Position);

/// <summary>Holds the displayed library section and the independent likes and playlist filters</summary>
internal sealed class LibraryPageState
{
    internal readonly ObservableValue<string> Title = new("");
    internal readonly ObservableValue<string> Status = new("");
    internal readonly ObservableValue<bool> Retry = new(false);
    internal bool LikesLoading;
    internal TrackPage? Likes;
    internal LibraryPage? Collection;
    internal string Source = "";
    internal readonly ObservableValue<bool> PlaylistVisible = new(false);
    internal readonly Storage.ResourceCache<string, CollectionDetail> Details = new(64, new Storage.CacheBudget(16 * 1024 * 1024), detail => 512L + detail.Tracks.Tracks.Length * 1024L);
    internal readonly ObservableValue<TrackViewMode> CollectionMode = new(TrackViewMode.List);
    internal string CollectionFilter = "";
    internal bool DescriptionExpanded;
    internal LibraryItem? Displayed;
    internal readonly ObservableValue<TrackViewMode> LikesMode = new(TrackViewMode.Cards);
    internal readonly ObservableValue<bool> LikesEmpty = new(false);
    internal readonly ObservableValue<string> LikesError = new("");
    internal string LikesFilter = "";
    internal readonly ObservableValue<bool> HasTracks = new(false);

    internal static string SectionTitle(Page target) => UiText.Get(target switch
    {
        Page.LibraryTracks => "library.likedTracks",
        Page.LibraryMixes => "home.mixesForYou",
        Page.LibraryPlaylists => "library.createdAndLikedPlaylists",
        Page.LibraryAlbums => "library.likedAlbums",
        Page.LibraryStations => "library.likedStations",
        Page.LibraryFollowing => "library.peopleYouFollow",
        Page.LibraryHistory => "history.listening.title",
        _ => "header.library"
    });

    private static string SectionSource(Page target) => target switch {
        Page.LibraryPlaylists or Page.LibraryAlbums => "collections", Page.LibraryStations => "stations",
        Page.LibraryFollowing => "following", Page.LibraryHistory => "history", Page.LibraryMixes => "mixes", _ => "recent" };

    internal void Open(Page target, IReadOnlyDictionary<string, LibraryPage> pages)
    {
        Title.Value = SectionTitle(target);
        Source = SectionSource(target);
        Collection = pages.GetValueOrDefault(Source);
    }

    internal void Present(Page page, LibraryItem? item)
    {
        if (Displayed?.Key != item?.Key)
        {
            CollectionFilter = "";
            DescriptionExpanded = false;
        }
        Displayed = item;
        PlaylistVisible.Value = page == Page.LibraryCollection && item?.Playlist != null;
    }

    internal SoundCloudTrack[] FilteredLikes(IEnumerable<SoundCloudTrack> tracks) =>
        tracks.Where(TrackFilter.CreateMatcher(LikesFilter.Trim())).ToArray();

    internal CollectionTrackEntry[] FilteredCollection()
    {
        var matches = TrackFilter.CreateMatcher(CollectionFilter.Trim());
        return (Collection?.Items ?? []).Select((item, index) => (item.Track, index))
            .Where(item => item.Track != null && matches(item.Track))
            .Select(item => new CollectionTrackEntry(item.Track!, item.index)).ToArray();
    }

    internal void Append(LibraryPage next)
    {
        if (Collection is not { } previous) return;
        Collection = new(previous.Items.Concat(next.Items).DistinctBy(item => item.Key).ToArray(), next.NextHref);
    }

    // Snapshot input text immediately, even when the debounced filter has not been applied.
    internal LibrarySnapshot Capture(string likesInput, string collectionInput) =>
        new(Collection, Source, Title.Value, Status.Value, Retry.Value, likesInput, collectionInput);

    internal void Restore(LibrarySnapshot saved)
    {
        Collection = saved.Collection;
        Source = saved.Source;
        Title.Value = UiText.Refresh(saved.Title);
        Status.Value = UiText.Refresh(saved.Status);
    }

    internal void ApplyLatest(NavigationRoute route)
    {
        if (route.Page == Page.LibraryCollection && route.Item is { } item &&
            Details.TryGetValue(item.Key, out var latest) && latest.Tracks.NextHref == null)
            Collection = new(latest.Tracks.Tracks.Select(LibraryItem.FromTrack).ToArray(), null);
    }

    // Rendering a collection sets its empty-state text. Restore any saved error afterwards.
    internal void RestoreStatus(LibrarySnapshot saved)
    {
        Status.Value = UiText.Refresh(saved.Status);
        Retry.Value = saved.Retry;
    }

    internal void Clear()
    {
        Details.Clear();
        Likes = null;
        Collection = null;
    }
}
