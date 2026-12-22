using Pookie.SoundCloud;

namespace Pookie.App;

internal enum SearchBlockKind { Hero, Cards, Track, LibraryTrack, Heading }

internal sealed class SearchBlock(SearchBlockKind Kind, string Title = "", LibraryItem? Item = null, LibraryItem[]? Items = null)
{
    /// <summary>Selects the presentation for this group of results.</summary>
    public SearchBlockKind Kind { get; } = Kind;
    /// <summary>Heading displayed above the results.</summary>
    public string Title { get; } = Title;
    /// <summary>Single featured result, when present.</summary>
    public LibraryItem? Item { get; set; } = Item;
    /// <summary>Entries displayed together in this result group.</summary>
    public LibraryItem[]? Items { get; set; } = Items;
}
