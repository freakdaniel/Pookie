using System.Text.Json;
using Pookie.SoundCloud;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyOptimisticLikeReadsAsync()
    {
        var transport = new LikesEditTransport { LikedIdsResponse = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var session = new WebSession("fixture", "optimistic-token", "Test");
        _runtime.Api.Session = session; _runtime.Api.Transport = transport;
        _navigation.CurrentPage.Value = Page.Home; _libraryView.State.Likes = null;
        _social.LikedLoading?.Cancel(); _social.LikedTask = null; _social.LikedIdsReady = false; _social.LikedIds.Clear();
        var track = new SoundCloudTrack { Id = 99001, Title = "Optimistic fixture" };
        _playbackState.CurrentTrack = track; _social.UpdateLikeState();
        var like = _social.ToggleTrackLikeAsync(track);
        if (!_social.IsLiked.Value || !_social.IsTrackLiked(track) || transport.Requests != 0)
            throw new InvalidOperationException("Like waited for initial ID/session verification before updating its appearance.");
        await _social.ToggleTrackLikeAsync(track);
        transport.LikedIdsResponse.SetResult(JsonDocument.Parse("[99001]"));
        await WaitForLikedLayoutAsync(() => transport.Requests == 1);
        if (!transport.LastLiked || !_social.IsLiked.Value)
            throw new InvalidOperationException("Initial ID loading inverted the user's already-visible like intent.");
        _social.LikedIds.Clear(); _social.UpdateLikeState();
        if (!_social.IsLiked.Value) throw new InvalidOperationException("A background cache refresh erased the pending like.");
        transport.Complete(track.Id); await like;
        if (!_social.IsLiked.Value || !_social.LikedIds.Contains(track.Id) || _social.IsLikePending(track))
            throw new InvalidOperationException("Acknowledged like was not committed to the confirmed state.");

        _playbackState.CurrentTrack = track = track with { Id = 99002 }; _social.UpdateLikeState();
        like = _social.ToggleTrackLikeAsync(track);
        if (!_social.IsLiked.Value || _social.LikedIds.Contains(track.Id)) throw new InvalidOperationException("Pending addition was not independent of confirmed likes.");
        transport.Fail(track.Id);
        var failed = false;
        try { await like; }
        catch (HttpRequestException) { failed = true; }
        if (!failed || _social.IsLiked.Value || _social.IsTrackLiked(track) || _social.IsLikePending(track))
            throw new InvalidOperationException("Rejected addition did not roll back its selection.");

        like = _social.ToggleTrackLikeAsync(track);
        _social.LikedLoading!.Cancel();
        var canceled = false;
        try { await like; }
        catch (OperationCanceledException) { canceled = true; }
        transport.Complete(track.Id);
        if (!canceled || _social.IsLiked.Value || _social.LikedIds.Contains(track.Id) || _social.IsLikePending(track))
            throw new InvalidOperationException("Cancellation or its late completion retained an unconfirmed like.");
        _social.LikedLoading.Dispose(); _social.LikedLoading = null; _social.LikedTask = null;

        _playbackState.CurrentTrack = track = track with { Id = 99003 }; _social.UpdateLikeState();
        like = _social.ToggleTrackLikeAsync(track);
        _runtime.Api.Session = session with { AccessToken = "another-account" };
        _social.LikedIds.Clear(); _social.UpdateLikeState();
        if (_social.IsLiked.Value) throw new InvalidOperationException("Another account inherited a pending selection.");
        transport.Complete(track.Id); await like;
        if (_social.IsLiked.Value || _social.LikedIds.Contains(track.Id) || _social.PendingLikes.Count != 0)
            throw new InvalidOperationException("Late acknowledgement changed another account.");

        transport = new() { LikedIdsResponse = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        _runtime.Api.Transport = transport; _social.LikedIdsReady = false; _social.LikedTask = null;
        like = _social.ToggleTrackLikeAsync(track);
        if (!_social.IsLiked.Value) throw new InvalidOperationException("Initial check did not retain the optimistic selection.");
        transport.LikedIdsResponse.SetException(new HttpRequestException("Fixture initial verification failed"));
        failed = false;
        try { await like; }
        catch (HttpRequestException) { failed = true; }
        if (!failed || _social.IsLiked.Value || transport.Requests != 0 || _social.IsLikePending(track))
            throw new InvalidOperationException("Failed initial verification retained the like or sent a mutation.");
        Console.WriteLine("UI_OPTIMISTIC_LIKES_OK: initial verification, captured intent, background refresh, success, rejection, cancellation and account isolation");
    }
}
