namespace Pookie.SoundCloud;

/// <summary>Groups of collections shown on the discovery page.</summary>
/// <param name="Mixes">Personalized mixes.</param>
/// <param name="MadeForYou">Recommendations selected for this account.</param>
/// <param name="Trending">Trending collections.</param>
public sealed record SoundCloudDiscoverShelves(LibraryItem[] Mixes, LibraryItem[] MadeForYou, LibraryItem[] Trending);
