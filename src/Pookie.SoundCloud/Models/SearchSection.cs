namespace Pookie.SoundCloud;

/// <summary>Restricts the types returned by a search.</summary>
public enum SearchSection
{
    /// <summary>Include all supported result types.</summary>
    All,
    /// <summary>Search recordings.</summary>
    Tracks,
    /// <summary>Search user profiles.</summary>
    People,
    /// <summary>Search album releases.</summary>
    Albums,
    /// <summary>Search playlists separately from albums.</summary>
    Playlists
}
