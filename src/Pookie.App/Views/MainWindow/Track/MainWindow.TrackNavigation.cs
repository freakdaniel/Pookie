using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private Task OpenTrackFromRowAsync(SoundCloudTrack track, FrameworkElement source)
    {
        ChartOrigin? origin = null;
        if (page.Value == Page.Home && homeChartDetail is { } chart && homeChart.IsAncestorOf(source))
            origin = new(chart, null);
        else if (page.Value == Page.LibraryCollection && CollectionTrackView.IsAncestorOf(source) &&
            libraryState.Displayed?.Playlist?.Urn.Contains(":trending-by-genre:", StringComparison.Ordinal) == true && libraryState.Collection is { } collection)
        {
            var tracks = collection.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray();
            origin = new(new(libraryState.Displayed, new(tracks, collection.NextHref)), PagePlaybackFilter);
        }
        return trackDetails.OpenAsync(track, originChart: origin);
    }

    private bool TrackScrollInMotion() => smoothScrolls.TryGetValue(shellScroll, out var motion) && motion.IsRunning;

    private void AttachTrackTitle(TextBlock title, Func<SoundCloudTrack?> track)
    {
        title.Cursor = CursorType.Hand;
        AttachTextLinkHover(title, normal => Color.FromArgb((byte)Math.Round(normal.A * .72), normal.R, normal.G, normal.B));
        title.MouseDown += args =>
        {
            if (args.Button != MouseButton.Left || track() is not { } item) return;
            args.Handled = true;
            Run(() => OpenTrackFromRowAsync(item, title));
        };
    }
}
