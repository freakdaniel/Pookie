using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class LikesPage
{
    private ItemsControl CreateLikedCompactList()
    {
        var result = ShellAppearance.ViewportList().Items(Array.Empty<SoundCloudTrack>(), track => track.Title)
            .ItemsLayout(new RowsLayout { ItemHeight = 64 }).Background(Color.Transparent).BorderThickness(0).Padding(0).ItemPadding(new Thickness(0));
        result.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = Ui.CreateCompactTrackRow(); context.Register("row", row.Root);
            if (OperatingSystem.IsLinux()) row.Root.CacheMode = new BitmapCache();
            return CreateLikedItemMotion(row.Root, result, context);
        }, (_, track, _, context) =>
        {
            BindLikedItemMotion(context, track.Id);
            Ui.BindCompactTrackRow(Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row")), track);
        }, (_, _, _, context) =>
        {
            LibraryCards.ClearLikedItemMotion(context);
            Ui.BindCompactTrackRow(Ui.RowState.CompactTrackRows.Single(row => row.Root == context.Get<Grid>("row")), null);
        });
        return result;
    }
}
