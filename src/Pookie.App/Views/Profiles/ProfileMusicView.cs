using System.Globalization;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal enum ProfileTrackOrder
{
    /// <summary>Most recently published tracks first</summary>
    Newest,
    /// <summary>Earliest publications first</summary>
    Oldest,
    /// <summary>Most plays first, with newer publications breaking ties</summary>
    Popular
}

internal sealed class ProfileMusicView(UserSection section)
{
    internal string Filter { get; set; } = "";
    internal ProfileTrackOrder Order { get; set; }
    internal bool Searching => !string.IsNullOrWhiteSpace(Filter);
    internal bool ReadAll => Searching || Order != ProfileTrackOrder.Newest;

    // Continue the queue through SoundCloud's chronological pages only when they
    // can be appended in display order. The queue applies its own copy of Filter.
    private string? QueueCursor(LibraryPage page) => Order == ProfileTrackOrder.Newest ? page.NextHref : null;

    private readonly HashSet<string> visited = [];
    internal bool HasRead(string cursor) => visited.Contains(cursor);

    internal void RecordPages(string? first, HashSet<string> cursors, string? next)
    {
        if (first == null) visited.Clear();
        foreach (var cursor in cursors)
            if (cursor != next) visited.Add(cursor);
    }

    private LibraryPage? source, result;
    private string? lastFilter;
    private ProfileTrackOrder lastOrder;

    internal LibraryPage Project(LibraryPage page)
    {
        if (ReferenceEquals(source, page) && lastFilter == Filter && lastOrder == Order) return result!;
        var items = page.Items.AsEnumerable();
        if (Searching)
        {
            var matches = TrackFilter.CreateMatcher(Filter);
            items = items.Where(item => item.Track is { } track ? matches(track)
                : TrackFilter.MatchesText(item.Title + " " + item.Subtitle, Filter));
        }
        if (section == UserSection.Tracks)
        {
            items = items.Where(item => item.Track != null);
            items = Order switch
            {
                ProfileTrackOrder.Popular => items.OrderByDescending(item => item.Track!.PlaybackCount).ThenByDescending(Published),
                ProfileTrackOrder.Oldest => items.OrderBy(item => Published(item) ?? DateTimeOffset.MaxValue),
                _ => items.OrderByDescending(Published)
            };
        }

        source = page;
        lastFilter = Filter;
        lastOrder = Order;
        return result = section == UserSection.Likes && !Searching
            ? page : page with { Items = items.ToArray(), NextHref = QueueCursor(page) };
    }

    private static DateTimeOffset? Published(LibraryItem item) =>
        DateTimeOffset.TryParse(item.Track?.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
}
