using Pookie.Localization;
using Pookie.App.Playback;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private readonly PlaybackHistoryService playbackHistory;

    private static string? PlaybackHistoryContextUrn(LibraryItem? item)
    {
        var urn = item?.Playlist is { } playlist ? string.IsNullOrEmpty(playlist.Urn) ? $"soundcloud:playlists:{playlist.Id}" : playlist.Urn :
            item?.User is { Id: > 0 } user ? $"soundcloud:users:{user.Id}" : null;
        return BrowserRequestCommand.IsHistoryContextUrn(urn) ? urn : null;
    }

    private void BeginPlaybackHistory(PlaybackEntry entry) =>
        playbackHistory.Begin(!demo && preferences.SendPlaybackHistory,
            entry.Origin == PlaybackEntryOrigin.Context ? playbackQueue.Context?.ResourceUrn : null);

    private void PollPlaybackHistory(double position, bool audible)
    {
        if (!preferences.SendPlaybackHistory || current == null) return;
        if (playbackHistory.Poll(current.Id, position, audible, lifetime.Token) is { } submission)
            Run(() => ApplyHistoryResultAsync(submission));
    }

    private async Task ApplyHistoryResultAsync(Task<PlaybackHistoryService.Outcome> submission)
    {
        var result = await submission;
        if (disposed) return;
        if (result == PlaybackHistoryService.Outcome.Failed) status.Value = UiText.Get("history.sync.failed");
        if (result != PlaybackHistoryService.Outcome.Recorded) return;
        library.HistoryRecorded();
        homeController.Invalidate();
    }
}
