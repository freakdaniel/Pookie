using Aprillz.MewUI.Controls;
using Aprillz.MewUI;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class TrackPageHost
{
    internal Task OpenTrackFromRowAsync(SoundCloudTrack track, FrameworkElement source)
    {
        ChartOrigin? origin = null;
        if (Ui.Navigation.CurrentPage.Value == Page.Home && Ui.Home.HomeChartDetail is { } chart && Ui.Home.HomeChart.IsAncestorOf(source))
            origin = new(chart, null);
        else if (Ui.Navigation.CurrentPage.Value == Page.LibraryCollection && Ui.Collection.CollectionTrackView.IsAncestorOf(source) &&
            Ui.LibraryView.State.Displayed?.Playlist?.Urn.Contains(":trending-by-genre:", StringComparison.Ordinal) == true && Ui.LibraryView.State.Collection is { } collection)
        {
            var tracks = collection.Items.Select(item => item.Track).OfType<SoundCloudTrack>().ToArray();
            origin = new(new(Ui.LibraryView.State.Displayed, new(tracks, collection.NextHref)), Ui.Queue.PagePlaybackFilter);
        }
        return Details.OpenAsync(track, originChart: origin);
    }

    internal bool TrackScrollInMotion() => Ui.Navigation.SmoothScrolls.TryGetValue(Ui.ShellControls.ShellScroll, out var motion) && motion.IsRunning;

    internal void AttachTrackTitle(TextBlock title, Func<SoundCloudTrack?> track)
    {
        title.Cursor = CursorType.Hand;
        TextLinkEffects.AttachHover(title, normal => Color.FromArgb((byte)Math.Round(normal.A * .72), normal.R, normal.G, normal.B));
        title.MouseDown += args =>
        {
            if (args.Button != MouseButton.Left || track() is not { } item) return;
            args.Handled = true;
            Ui.Runtime.Run(() => OpenTrackFromRowAsync(item, title));
        };
    }
}
