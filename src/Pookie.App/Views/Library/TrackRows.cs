using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal delegate void BindCompactTrackRowAction(CompactTrackRow row, SoundCloudTrack? track, bool loadArtwork = true);
internal delegate CompactTrackRow CreateCompactTrackRowAction(Action<SoundCloudTrack>? select = null, Color? secondary = null, bool queueRow = false, bool collectionRow = false, Action? open = null, bool dense = false, bool miniature = false);
internal delegate void RefreshLikedRowsAction(double? seconds = null);

internal sealed partial class TrackRows
{
    internal sealed record Dependencies(
        WindowRuntime Runtime,
        WindowAccount Identity,
        TrackRowState RowState,
        PlayerControls PlayerControls,
        WindowNavigation Navigation,
        ShellControls ShellControls,
        PlaybackSessionState PlaybackState,
        PlaylistDialogState DialogsView,
        ArtworkPresentation Artwork,
        QueuePresentation Queue,
        SocialActions Social,
        PlaybackCoordinator Playback,
        LikesPage Likes,
        Action RefreshSearchPlayback,
        Action<UIElement, Func<SoundCloudUser?>> AttachUserLink,
        Action<LikedTrackRow> ConfigureScrollingWaveRow,
        Func<bool> GetLibraryPointerPaused,
        Action RefreshCollectionPlayback,
        Func<CompactTrackRow, bool> UsesCompactHoverPause,
        Func<SoundCloudTrack, Task> OpenPlaylistPickerAsync,
        Action<TextBlock, Func<SoundCloudTrack?>> AttachTrackTitle,
        Action RefreshTrackPlayback,
        Action RefreshTrackPosition,
        Func<SoundCloudTrack, FrameworkElement, Task> OpenTrackFromRowAsync,
        Action RefreshChatRows,
        Action<long, double> RefreshChatPosition);

    private readonly Dependencies Ui;

    internal TrackRows(Dependencies dependencies) => Ui = dependencies;

    private ListBox CreateTrackList()
    {
        var result = new ListBox().Items(Array.Empty<string>()).ItemsLayout(new RowsLayout { ItemHeight = 64 })
            .Background(Color.Transparent).BorderThickness(0).CornerRadius(12);
        result.ZebraStriping = false;
        result.ItemTemplate = new DelegateTemplate<SoundCloudTrack>(context =>
        {
            var row = CreateCompactTrackRow();
            context.Register("row", row.Root); return row.Root;
        }, (_, track, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.First(row => row.Root == context.Get<Grid>("row"));
            BindCompactTrackRow(row, track);
        }, (_, _, _, context) =>
        {
            var row = Ui.RowState.CompactTrackRows.First(row => row.Root == context.Get<Grid>("row"));
            BindCompactTrackRow(row, null);
        });
        return result;
    }

    internal void InitializeMenu()
    {
        Ui.RowState.Menu = new(Ui.Queue.State, Ui.Queue.RefreshQueue, (track, row) => Ui.Runtime.Run(() => Ui.OpenTrackFromRowAsync(track, row)),
            track => Ui.Runtime.Run(() => Ui.Queue.StartTrackRadioAsync(track)), Ui.Queue.CanStartTrackRadio, Ui.Queue.EnqueueTrack,
            track => Ui.Runtime.Run(() => Ui.OpenPlaylistPickerAsync(track)), () => Ui.Identity.User != null && !Ui.Runtime.Demo, Ui.DialogsView.ShareDialog.OpenTrack,
            CopyTrackLink, track => Ui.Runtime.Run(() => Ui.Social.ToggleTrackRepostAsync(track)), Ui.Social.CanRepostTrack);
    }

    internal void InitializeList()
    {
        Ui.RowState.TrackList = CreateTrackList();
    }

    internal void ReleaseRenderingResources()
    {
        foreach (var row in Ui.RowState.LikedRows.Values) row.ReleaseRenderingResources();
    }
}
