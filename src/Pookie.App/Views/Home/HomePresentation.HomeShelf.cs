using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class HomePresentation
{
    internal CollectionCardView CreateHomeShelfCard(LibraryItem item, bool responsive = false)
    {
        var card = Ui.Library.CreateCollectionCardView(responsive);
        card.Item = item;
        card.SetArtist(false);
        if (!responsive)
        {
            card.SetSize(HomeShelf.CoverSize);
            card.Root.Width = HomeShelf.CoverSize;
        }
        card.Title.Text = item.Title;
        card.Author.Text = item.Subtitle;
        card.Root.Click += () => Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item));
        Ui.Library.RefreshCollectionCardPlayback(card, animate: false);
        Ui.Artwork.Covers.SetCollectionArtwork(card.Cover, item);
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.GetCollectionArtworkAsync(item);
            if (!Ui.Runtime.IsDisposed && ReferenceEquals(card.Item, item))
                Ui.Artwork.Covers.SetCollectionArtwork(card.Cover, item, source, finished: true);
        });
        return card;
    }
}
