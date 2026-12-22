using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class ProfilePresentation
{
    internal sealed record SidebarPlaylistRow(LibraryItem Item, Grid Root, Image Cover, TrackArtworkOverlay Overlay,
        InkBorder HoverFill, TextBlock Title, TextBlock Author);
    internal readonly List<SidebarPlaylistRow> UserSidebarPlaylists = [];

    private FrameworkElement UserSidebarPlaylist(LibraryItem item, long profileId)
    {
        var playlist = item.Playlist!;
        var cover = new Image().Width(CompactTrackRow.CoverSize).Height(CompactTrackRow.CoverSize).StretchMode(Stretch.UniformToFill);
        var overlay = Ui.Artwork.Covers.CreateCoverPlayback(cover, () => Ui.Runtime.Run(() => Ui.Library.PlayLibraryCollectionAsync(item)),
            30, 18, Color.FromArgb(170, 0, 0, 0)).Width(CompactTrackRow.CoverSize).Height(CompactTrackRow.CoverSize);
        var frame = new Border().Width(CompactTrackRow.CoverSize).Height(CompactTrackRow.CoverSize).CornerRadius(5).ClipToBounds()
            .Child(Ui.Artwork.Covers.ArtworkLayer(cover).Children(overlay));
        var title = new TextBlock().Text(item.Title).FontSize(14).SemiBold().Left().Height(21).TextTrimming(TextTrimming.CharacterEllipsis);
        var author = new TextBlock().Text(playlist.User?.Username ?? item.Subtitle).FontSize(12).Foreground(ShellAppearance.Muted)
            .Left().Height(19).TextTrimming(TextTrimming.CharacterEllipsis);
        var count = playlist.TrackCount;
        var statistics = new StackPanel().Vertical().Spacing(2).Right().CenterVertical().Children(
            new StackPanel().Horizontal().Spacing(4).Right().Children(Icons.View("list-bullets", 12, ShellAppearance.Muted),
                new TextBlock().Text(item.IsAlbum ? UiText.Get("common.album") : UiText.Get("common.playlist")).FontSize(10).Foreground(ShellAppearance.Muted)),
            new TextBlock().Text(UiText.Compose($"{count} {UiText.Plural(count, "collection.track")}")).FontSize(11).Foreground(ShellAppearance.Muted).Right());
        var action = new Button().Background(Color.Transparent).BorderThickness(0).Padding(0)
            .Content(new Grid().Columns($"{CompactTrackRow.CoverSize},*").Rows("*").Spacing(12).Children(frame.CenterVertical(),
                new StackPanel().Vertical().CenterVertical().Column(1).Children(title, author)))
            .OnClick(() => Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item)));
        ((FrameworkElement)action.Content!).HorizontalAlignment = HorizontalAlignment.Stretch;
        var root = new ViewportGrid().Columns("*,Auto").Rows("*").Spacing(8).Padding(8, 6).Height(64).Margin(-8, 0, -8, 0);
        var hover = new InkBorder().CornerRadius(10).Background(Color.FromArgb(22, 255, 255, 255))
            .BorderThickness(0).Padding(0).Margin(-8, -6).ColumnSpan(2);
        hover.Strength = 0; hover.IsHitTestVisible = false;
        hover.Transitions = [Transition.Create(InkBorder.StrengthProperty, 150)];
        root.Children(hover, action, statistics.Column(1));
        var row = new SidebarPlaylistRow(item, root, cover, overlay, hover, title, author);
        UserSidebarPlaylists.Add(row);
        AttachUserLink(author, () => playlist.User);
        title.Cursor = CursorType.Hand;
        TextLinkEffects.AttachHover(title, normal => Color.FromArgb((byte)Math.Round(normal.A * .72), normal.R, normal.G, normal.B));
        title.MouseDown += args =>
        {
            if (args.Button != MouseButton.Left) return;
            args.Handled = true; Ui.Runtime.Run(() => Ui.Library.OpenLibraryItemAsync(item));
        };
        root.MouseEnter += _ => RefreshUserSidebarPlaylist(row);
        root.MouseLeave += _ => RefreshUserSidebarPlaylist(row);
        foreach (var button in new[] { action, overlay.PlaybackButton! })
        {
            KeyboardFocusFeedback.Attach(button);
            button.GotFocus += () => RefreshUserSidebarPlaylist(row);
            button.LostFocus += () => RefreshUserSidebarPlaylist(row);
        }
        RefreshUserSidebarPlaylist(row);
        Ui.Artwork.Covers.SetCardArtwork(cover, null, item.ArtworkUrl, "music-notes");
        var generation = Ui.Navigation.NavigationGeneration;
        Ui.Runtime.Run(async () =>
        {
            var source = await Ui.Artwork.Loader.CompactArtworkAsync(item.ArtworkUrl, Ui.Artwork.Loader.CompactArtworkSide(CompactTrackRow.CoverSize));
            if (IsUserProfileCurrent(profileId, generation) && UserSidebarPlaylists.Contains(row))
                Ui.Artwork.Covers.SetCardArtwork(cover, source, item.ArtworkUrl, "music-notes", finished: true);
        });
        return root;
    }

    private void RefreshUserSidebarPlaylist(SidebarPlaylistRow row)
    {
        var selected = Ui.PlaybackState.CurrentTrack != null && Ui.Queue.State.Context?.Key == row.Item.Key;
        var hovered = row.Root.IsMouseOver || row.Root.IsFocusWithin &&
            Ui.Runtime.Window.FocusManager.FocusedElement is Control focused && KeyboardFocusFeedback.IsVisible(focused);
        row.HoverFill.Strength = selected || hovered ? 1 : 0;
        row.Overlay.SetHovered(hovered);
        row.Overlay.SetPlaying(selected, Ui.PlaybackState.IsPlaying.Value);
    }

    private void ClearUserSidebarPlaylists()
    {
        foreach (var row in UserSidebarPlaylists) { row.Overlay.Reset(); Ui.Artwork.Covers.ClearCardArtwork(row.Cover); }
        UserSidebarPlaylists.Clear();
    }
}
