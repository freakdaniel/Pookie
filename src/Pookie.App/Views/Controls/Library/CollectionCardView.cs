using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Shared collection tile, including artist layout and playback feedback</summary>
internal sealed record CollectionCardView(Button Root, Image Cover, Border Frame, TextBlock Title, TextBlock Author,
    StackPanel Subtitle, Image Followers, TrackArtworkOverlay Playback)
{
    internal Image GoPlusBadge { get; init; } = null!;
    internal LibraryItem? Item
    {
        get;
        set
        {
            field = value;
            GoPlusBadge.IsVisible = value?.Track?.IsGoPlus == true;
        }
    }
    internal AnimatedContextMenu? TrackMenu { get; set; }
    internal AnimatedContextMenu? PlaylistMenu { get; set; }
    internal bool Artist { get; private set; }

    internal void SetArtist(bool artist)
    {
        Artist = artist;
        SetCollectionArtist(Title, Subtitle, Followers, artist);
    }

    internal void SetSize(double size)
    {
        Frame.Width = Frame.Height = Cover.Width = Cover.Height = Title.Width = size;
        Author.MaxWidth = Math.Max(0, size - (Artist ? 17 : 0));
        Frame.CornerRadius = Artist ? size / 2 : 6;
    }

    internal static void SetCollectionArtist(TextBlock title, StackPanel subtitle, Image followers, bool artist)
    {
        title.TextAlignment = artist ? TextAlignment.Center : TextAlignment.Left;
        subtitle.HorizontalAlignment = artist ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        followers.IsVisible = artist;
        title.Margin = new Thickness(0, artist ? 12 : 7, 0, 0);
    }
}
