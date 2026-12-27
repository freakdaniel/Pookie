using Aprillz.MewUI.Controls;
using Aprillz.MewUI;

namespace Pookie.App;

internal sealed partial class LibraryPresentation
{
    // Library collections and track subsections share typography, artwork and
    // profile treatment; only their grid measurement differs.
    internal CollectionCardView CreateCollectionCardView(bool responsive = false)
    {
        var image = new Image().StretchMode(Stretch.UniformToFill);
        CollectionCardView card = null!;
        var playback = Ui.Artwork.Covers.CreateCoverPlayback(image, () =>
        {
            if (card.Item?.Playlist != null) Ui.Runtime.Run(() => PlayLibraryCollectionAsync(card.Item));
            else if (card.Item is { Track: { } track } item)
                Ui.Runtime.Run(() => Ui.Navigation.CurrentPage.Value == Page.Home ? Ui.PlayHomeTrackAsync(track, card.Root) : OpenLibraryItemAsync(item, collectionCardPositions.GetValueOrDefault(card.Root)));
        });
        var badge = Icons.GoPlus().Top().Right().Margin(8);
        var zoom = new ArtworkHoverZoom(Ui.Artwork.Covers.ArtworkLayer(image).Children(playback, badge));
        var frame = new Border().CornerRadius(6).ClipToBounds().Child(zoom);
        var title = new TextBlock().FontSize(13).SemiBold().Height(20).TextTrimming(TextTrimming.CharacterEllipsis);
        var author = new TextBlock().FontSize(12).SemiBold().Height(19).Foreground(ShellAppearance.Muted).TextTrimming(TextTrimming.CharacterEllipsis);
        var followers = Icons.View("user", 13, ShellAppearance.MutedIcon).CenterVertical();
        var subtitle = new StackPanel().Horizontal().Spacing(4).Children(followers, author.CenterVertical());
        title.Margin(0, 7, 0, 0);
        var root = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0).Top();
        if (OperatingSystem.IsLinux()) root.CacheMode = new BitmapCache();
        zoom.Follow(root);
        card = new CollectionCardView(root, image, frame, title, author, subtitle, followers, playback) { GoPlusBadge = badge };
        CollectionPlaybackViews.Add(root, card);
        Ui.AttachUserLink(author, () => card.Item?.Playlist?.User ?? card.Item?.Track?.User ?? card.Item?.User);
        root.MouseEnter += _ => playback.SetHovered(card.Item?.Playlist != null || card.Item?.Track is { } track && Ui.Queue.State.CanPlay(track));
        root.MouseLeave += _ => playback.SetHovered(false);
        root.Content = responsive
            ? new TrackCollectionTile(frame, new StackPanel().Vertical().Spacing(1).Children(title, subtitle), resize: card.SetSize).Initialize()
            : new StackPanel().Vertical().Spacing(1).Children(frame, title, subtitle);
        ((FrameworkElement)root.Content).HorizontalAlignment = HorizontalAlignment.Stretch;
        return card;
    }
}
