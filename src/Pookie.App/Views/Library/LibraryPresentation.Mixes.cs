using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LibraryPresentation
{
    private const int OverviewMixCount = 7;

    internal TrackCollectionGrid LibraryMixGrid { get; private set; } = null!;

    internal LibraryLoadingView LibraryMixLoading { get; private set; } = null!;
    private TextBlock libraryMixEmpty = null!;

    internal LibraryItem[] LibraryMixItems { get; private set; } = [];

    private StackPanel LibraryMixOverview()
    {
        LibraryMixGrid = new TrackCollectionGrid(OverviewMixCount, minimumWidth: 0, gap: 12);
        libraryMixEmpty = new TextBlock().FontSize(13).Foreground(ShellAppearance.Muted).TextWrapping(TextWrapping.Wrap).IsVisible(false);
        LibraryMixLoading = CreateLibraryLoadingView(LibraryMixGrid, preview: true);
        return new StackPanel().Vertical().Spacing(18).Children(
            SectionHeader(LibraryPageState.SectionTitle(Page.LibraryMixes), () => Ui.Runtime.Run(() => ShowLibrarySectionAsync(Page.LibraryMixes))),
            LibraryMixLoading.Root, libraryMixEmpty);
    }

    internal void CachePersonalMixes(SoundCloudDiscoverShelves discover)
    {
        Catalog.Store("mixes", new(discover.Mixes.Concat(discover.MadeForYou).DistinctBy(item => item.Key).ToArray(), null));
        Overview.Ready.Add("mixes");
        Overview.Errors.Remove("mixes");
    }

    private void RefreshLibraryMixOverview()
    {
        if (LibraryMixGrid == null) return;
        var items = LibraryItems("mixes").Take(OverviewMixCount).ToArray();
        if (!LibraryMixItems.SequenceEqual(items))
        {
            LibraryMixItems = items;
            foreach (var button in LibraryMixGrid.Children.OfType<Button>())
            {
                var card = CollectionCard(button);
                card.Item = null;
                Ui.Artwork.Covers.StopCardArtwork(card.Cover);
            }
            LibraryMixGrid.Clear();
            foreach (var item in items)
                LibraryMixGrid.Add(Ui.CreateHomeShelfCard(item, responsive: true).Root);
        }
        var pending = Overview.Pending.Contains("mixes");
        var error = Overview.Errors.GetValueOrDefault("mixes");
        LibraryMixLoading.SetLoading(items.Length == 0 && pending);
        LibraryMixLoading.Root.IsVisible = items.Length > 0 || pending;
        libraryMixEmpty.IsVisible = (items.Length == 0 && !pending) || error != null;
        libraryMixEmpty.Text = error ?? (Ui.Identity.User == null && !Ui.Runtime.Demo ? UiText.Get("auth.required.mixes") : UiText.Get("mixes.empty.personalized"));
    }
}
