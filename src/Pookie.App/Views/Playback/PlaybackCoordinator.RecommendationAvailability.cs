using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class PlaybackCoordinator
{

    internal bool AllowsRecommendation(SoundCloudTrack track) =>
        Ui.Queue.State.CanPlay(track) && Ui.PlaybackState.UnavailableRecommendations.GetValueOrDefault(track.Id) <= DateTimeOffset.UtcNow;

    private bool RememberUnavailableRecommendation(SoundCloudTrack track, Exception error)
    {
        if (error is not SoundCloudException { TrackUnavailable: true, RequiresBrowserVerification: false } failure) return false;
        // Deletion is stable; access restrictions can change much sooner.
        Ui.PlaybackState.UnavailableRecommendations[track.Id] = DateTimeOffset.UtcNow + (failure.StatusCode is 404 or 410 ? TimeSpan.FromDays(30) : TimeSpan.FromHours(1));
        Ui.Queue.State.RemoveUnavailableRecommendation(track.Id);
        Ui.Queue.RefreshQueue();
        Pookie.Logging.AppLog.For("Pookie.Radio").Information("Недоступный трек {TrackId} исключён из рекомендаций; HTTP {StatusCode}", track.Id, failure.StatusCode);
        return true;
    }

    private async Task ContinueAfterUnavailableRecommendationAsync(long generation, int skipped)
    {
        if (skipped >= 5) { Ui.Navigation.Status.Value = UiText.Get("queue.continuation.unavailable"); return; }
        var version = Ui.Queue.State.SourceVersion;
        for (var attempt = 0; attempt < 3 && !Ui.Queue.State.Snapshot.Upcoming.Any() && Ui.Queue.State.Snapshot.CanLoadRecommendations; attempt++)
        {
            await Ui.Queue.QueueLoader.EnsureAheadAsync(force: true);
            if (Ui.Runtime.IsDisposed || generation != Ui.PlaybackState.PlayGeneration || version != Ui.Queue.State.SourceVersion) return;
        }
        if (Ui.Runtime.IsDisposed || generation != Ui.PlaybackState.PlayGeneration || version != Ui.Queue.State.SourceVersion) return;
        var next = Ui.Queue.State.Next();
        if (next != null) await PlayAsync(next.Track, unavailableSkips: skipped + 1);
        else { Ui.Queue.EndPlayback(); Ui.Navigation.Status.Value = UiText.Get("queue.continuation.empty"); }
    }
}
