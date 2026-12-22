using Pookie.Localization;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private CollectionCardView CreateHomeShelfCard(LibraryItem item, bool responsive = false)
    {
        var card = CreateCollectionCardView(responsive);
        card.Item = item;
        card.SetArtist(false);
        if (!responsive)
        {
            card.SetSize(HomeShelf.CoverSize);
            card.Root.Width = HomeShelf.CoverSize;
        }
        card.Title.Text = item.Title;
        card.Author.Text = item.Subtitle;
        card.Root.Click += () => Run(() => OpenLibraryItemAsync(item));
        RefreshCollectionCardPlayback(card, animate: false);
        covers.SetCollectionArtwork(card.Cover, item);
        Run(async () =>
        {
            var source = await artworkLoader.GetCollectionArtworkAsync(item);
            if (!disposed && ReferenceEquals(card.Item, item))
                covers.SetCollectionArtwork(card.Cover, item, source, finished: true);
        });
        return card;
    }
}
