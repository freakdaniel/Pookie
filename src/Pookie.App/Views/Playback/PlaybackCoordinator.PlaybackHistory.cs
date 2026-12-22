using Pookie.App.Playback;
using Pookie.Localization;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{
    internal PlaybackHistoryService PlaybackHistory { get; private set; } = null!;

    internal void BeginPlaybackHistory(PlaybackEntry entry) =>
        PlaybackHistory.Begin(!Ui.Runtime.Demo && Ui.Options.Preferences.SendPlaybackHistory,
            entry.Origin == PlaybackEntryOrigin.Context ? Ui.Queue.State.Context?.ResourceUrn : null);

    private void PollPlaybackHistory(double position, bool audible)
    {
        if (!Ui.Options.Preferences.SendPlaybackHistory || Ui.PlaybackState.CurrentTrack == null) return;
        if (PlaybackHistory.Poll(Ui.PlaybackState.CurrentTrack.Id, position, audible, Ui.Runtime.Lifetime.Token) is { } submission)
            Ui.Runtime.Run(() => ApplyHistoryResultAsync(submission));
    }

    private async Task ApplyHistoryResultAsync(Task<PlaybackHistoryService.Outcome> submission)
    {
        var result = await submission;
        if (Ui.Runtime.IsDisposed) return;
        if (result == PlaybackHistoryService.Outcome.Failed) Ui.Navigation.Status.Value = UiText.Get("history.sync.failed");
        if (result != PlaybackHistoryService.Outcome.Recorded) return;
        Ui.Library.Catalog.HistoryRecorded();
        Ui.InvalidateHome();
    }
}
